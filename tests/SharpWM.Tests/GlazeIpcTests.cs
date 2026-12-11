using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using SharpWM.Common;
using SharpWM.Config;
using SharpWM.Core;
using SharpWM.Core.Ipc;

namespace SharpWM.Tests;

public class GlazeIpcTests
{
    private sealed class FakeClient : IIpcClient
    {
        public List<JsonObject> Sent { get; } = [];
        public void Send(string message) => Sent.Add(JsonNode.Parse(message)!.AsObject());

        public List<JsonObject> Events(string type) =>
            Sent.Where(m => (string?)m["messageType"] == "event_subscription"
                            && (string?)m["data"]!["eventType"] == type).ToList();
    }

    private static (WindowManager wm, WmState state, FakeWindowApi api, GlazeIpc ipc) Build()
    {
        var state = new WmState();
        WmStartup.Initialize(state, new WmConfig(),
            [new MonitorContainer { DeviceName = "D1", Bounds = new Rect(0, 0, 1000, 800), IsPrimary = true }]);
        var api = new FakeWindowApi();
        var wm = new WindowManager(state, api, new TilingEngine(0, 0));
        return (wm, state, api, new GlazeIpc(wm, api));
    }

    private static JsonObject Ask(GlazeIpc ipc, string message, IIpcClient? client = null)
    {
        var reply = JsonNode.Parse(ipc.Handle(client ?? new FakeClient(), message))!.AsObject();
        Assert.Equal("client_response", (string?)reply["messageType"]);
        Assert.Equal(message, (string?)reply["clientMessage"]);
        return reply;
    }

    private static JsonNode Data(GlazeIpc ipc, string message, IIpcClient? client = null)
    {
        var reply = Ask(ipc, message, client);
        Assert.True((bool)reply["success"]!, (string?)reply["error"]);
        return reply["data"]!;
    }

    [Fact]
    public void QueryMonitors_ListsDisplayedAndNonEmptyWorkspaces()
    {
        var (wm, _, api, ipc) = Build();
        api.AddWindow(1);
        wm.ManageExisting([1], 1);
        wm.ExecuteCommand("move --workspace 3");

        var monitors = Data(ipc, "query monitors")["monitors"]!.AsArray();

        var monitor = Assert.Single(monitors)!;
        Assert.Equal("monitor", (string?)monitor["type"]);
        Assert.True((bool)monitor["hasFocus"]!);
        Assert.Equal(800, (int)monitor["workingRect"]!["bottom"]!);
        var names = monitor["children"]!.AsArray().Select(w => (string?)w!["name"]).ToList();
        Assert.Equal(["1", "3"], names); // 2, 4, 5 are empty and hidden: not listed, as in GlazeWM
        var ws1 = monitor["children"]![0]!;
        Assert.True((bool)ws1["isDisplayed"]!);
        Assert.True((bool)ws1["hasFocus"]!);
        Assert.False((bool)monitor["children"]![1]!["isDisplayed"]!);
    }

    [Fact]
    public void QueryWindows_HasTitleProcessAndRect()
    {
        var (wm, _, api, ipc) = Build();
        api.AddWindow(1);
        api.AddWindow(2);
        api.Titles[1] = "Terminal";
        api.Processes[1] = "WindowsTerminal";
        wm.ManageExisting([1, 2], 1);

        var windows = Data(ipc, "query windows")["windows"]!.AsArray();

        Assert.Equal(2, windows.Count);
        var w = windows.First(x => (long)x!["handle"]! == 1)!;
        Assert.Equal("window", (string?)w["type"]);
        Assert.Equal("Terminal", (string?)w["title"]);
        Assert.Equal("WindowsTerminal", (string?)w["processName"]);
        Assert.Equal("tiling", (string?)w["state"]!["type"]);
        Assert.Equal("shown", (string?)w["displayState"]);
        Assert.Equal(500, (int)w["width"]!);
        Assert.Equal(0.5, (double)w["tilingSize"]!, 3);
    }

    [Fact]
    public void QueryWindows_ReportsTheCurrentTitle()
    {
        var (wm, _, api, ipc) = Build();
        api.AddWindow(1);
        wm.ManageExisting([1], 1);
        api.Titles[1] = "New tab - Browser";

        var w = Data(ipc, "query focused")["focused"]!;

        Assert.Equal("New tab - Browser", (string?)w["title"]);
    }

    [Fact]
    public void QueryFocused_ReturnsWindowOrWorkspace()
    {
        var (wm, _, api, ipc) = Build();
        Assert.Equal("workspace", (string?)Data(ipc, "query focused")["focused"]!["type"]);

        api.AddWindow(7);
        wm.ManageExisting([7], 7);

        var focused = Data(ipc, "query focused")["focused"]!;
        Assert.Equal("window", (string?)focused["type"]);
        Assert.Equal(7, (long)focused["handle"]!);
    }

    [Fact]
    public void OtherQueries_MatchGlazeWmShapes()
    {
        var (_, _, _, ipc) = Build();

        Assert.Empty(Data(ipc, "query binding-modes")["bindingModes"]!.AsArray());
        Assert.False((bool)Data(ipc, "query paused")["paused"]!);
        Assert.Equal("horizontal", (string?)Data(ipc, "query tiling-direction")["tilingDirection"]);
        Assert.NotNull((string?)Data(ipc, "query app-metadata")["version"]);
    }

    [Fact]
    public void Command_RunsThroughTheWindowManager()
    {
        var (_, state, _, ipc) = Build();

        var data = Data(ipc, "command focus --workspace 4");

        Assert.Equal("4", state.FocusedWorkspace!.Name);
        Assert.Equal(state.FocusedWorkspace.Id.ToString(), (string?)data["subjectContainerId"]);
    }

    [Fact]
    public void Command_WithId_IsAccepted()
    {
        var (_, state, _, ipc) = Build();

        Data(ipc, $"command --id {Guid.NewGuid()} focus --workspace 2");

        Assert.Equal("2", state.FocusedWorkspace!.Name);
    }

    [Theory]
    [InlineData("command fly --away")]
    [InlineData("query nothing")]
    [InlineData("hello")]
    [InlineData("sub --events not_an_event")]
    [InlineData("unsub --id 123")]
    public void InvalidMessages_ReplyWithError(string message)
    {
        var (_, _, _, ipc) = Build();

        var reply = Ask(ipc, message);

        Assert.False((bool)reply["success"]!);
        Assert.False(string.IsNullOrEmpty((string?)reply["error"]));
        Assert.Null(reply["data"]);
    }

    [Fact]
    public void Subscribe_ReceivesFocusAndWorkspaceEvents()
    {
        var (wm, _, api, ipc) = Build();
        var client = new FakeClient();
        var id = (string?)Data(ipc, "sub --events all", client)["subscriptionId"];
        client.Sent.Clear();

        api.AddWindow(1);
        wm.HandleEvent(WindowEventKind.Shown, 1);
        ipc.PublishChanges();

        var managed = Assert.Single(client.Events("window_managed"));
        Assert.Equal(id, (string?)managed["subscriptionId"]);
        Assert.Equal(1, (long)managed["data"]!["managedWindow"]!["handle"]!);
        Assert.Single(client.Events("focus_changed"));
        Assert.Single(client.Events("workspace_updated"));

        client.Sent.Clear();
        wm.ExecuteCommand("focus --workspace 2");
        ipc.PublishChanges();

        var activated = Assert.Single(client.Events("workspace_activated"));
        Assert.Equal("2", (string?)activated["data"]!["activatedWorkspace"]!["name"]);
        Assert.Single(client.Events("focus_changed"));
        Assert.Single(client.Events("workspace_updated")); // workspace 1 no longer displayed

        client.Sent.Clear();
        wm.ExecuteCommand("focus --workspace 1");
        ipc.PublishChanges();
        var deactivated = Assert.Single(client.Events("workspace_deactivated"));
        Assert.Equal("2", (string?)deactivated["data"]!["deactivatedName"]); // empty and hidden again
    }

    [Fact]
    public void Subscribe_OnlyRequestedEvents_AndUnsubscribe()
    {
        var (wm, _, api, ipc) = Build();
        var client = new FakeClient();
        var id = (string?)Data(ipc, "sub --events window_unmanaged", client)["subscriptionId"];
        api.AddWindow(1);
        wm.HandleEvent(WindowEventKind.Shown, 1);
        ipc.PublishChanges();
        Assert.Empty(client.Sent); // not subscribed to window_managed

        wm.HandleEvent(WindowEventKind.Destroyed, 1);
        ipc.PublishChanges();
        var unmanaged = Assert.Single(client.Events("window_unmanaged"));
        Assert.Equal(1, (long)unmanaged["data"]!["unmanagedHandle"]!);

        Data(ipc, $"unsub --id {id}", client);
        client.Sent.Clear();
        api.AddWindow(2);
        wm.HandleEvent(WindowEventKind.Shown, 2);
        wm.HandleEvent(WindowEventKind.Destroyed, 2);
        ipc.PublishChanges();
        Assert.Empty(client.Sent);
    }

    [Fact]
    public void TilingDirectionChange_IsPublished()
    {
        var (wm, _, api, ipc) = Build();
        api.AddWindow(1);
        wm.ManageExisting([1], 1);
        var client = new FakeClient();
        Data(ipc, "sub --events tiling_direction_changed", client);
        ipc.PublishChanges();
        client.Sent.Clear();

        wm.ExecuteCommand("tiling-direction toggle");
        ipc.PublishChanges();

        var e = Assert.Single(client.Events("tiling_direction_changed"));
        Assert.Equal("vertical", (string?)e["data"]!["newTilingDirection"]);
    }

    [Fact]
    public void RemovedClient_GetsNoEvents()
    {
        var (wm, _, api, ipc) = Build();
        var client = new FakeClient();
        Data(ipc, "sub --events all", client);
        ipc.RemoveClient(client);
        client.Sent.Clear();

        api.AddWindow(1);
        wm.HandleEvent(WindowEventKind.Shown, 1);
        ipc.PublishChanges();

        Assert.Empty(client.Sent);
        Assert.Equal(0, ipc.SubscriptionCount);
    }

    // ── Websocket transport ──────────────────────────────────────

    [Theory]
    [InlineData("http://localhost:1420", true)]
    [InlineData("http://asset.localhost", true)]
    [InlineData("https://tauri.localhost", true)]
    [InlineData("tauri://localhost", true)]
    [InlineData("http://127.0.0.1:5173", true)]
    [InlineData("https://evil.example.com", false)]
    [InlineData("http://localhost.evil.com", false)]
    [InlineData("null", false)]
    public void Origins(string origin, bool allowed) =>
        Assert.Equal(allowed, WebSocketServer.IsAllowedOrigin(origin));

    [Fact]
    public async Task WebSocket_RoundTrip()
    {
        var received = new TaskCompletionSource<string>();
        using var server = new WebSocketServer(0,
            onMessage: (client, text) => client.Send($"echo:{text}"),
            onClosed: _ => { });
        server.Start();

        using var ws = new ClientWebSocket();
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}"), CancellationToken.None);
        await ws.SendAsync(Encoding.UTF8.GetBytes("query monitors"), WebSocketMessageType.Text, true, CancellationToken.None);

        var buffer = new byte[1024];
        var result = await ws.ReceiveAsync(buffer, new CancellationTokenSource(5000).Token);

        Assert.Equal("echo:query monitors", Encoding.UTF8.GetString(buffer, 0, result.Count));
    }

    [Fact]
    public async Task WebSocket_RefusesForeignOrigin()
    {
        using var server = new WebSocketServer(0, (_, _) => { }, _ => { });
        server.Start();

        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "https://evil.example.com");

        await Assert.ThrowsAsync<WebSocketException>(() =>
            ws.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}"), CancellationToken.None));
    }

    [Fact]
    public async Task WebSocket_ReportsClosedClients()
    {
        var closed = new TaskCompletionSource();
        using var server = new WebSocketServer(0, (_, _) => { }, _ => closed.TrySetResult());
        server.Start();

        using (var ws = new ClientWebSocket())
        {
            await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{server.Port}"), CancellationToken.None);
            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
        }

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
