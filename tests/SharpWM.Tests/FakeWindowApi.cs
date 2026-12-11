using SharpWM.Common;

namespace SharpWM.Tests;

/// <summary>In-memory <see cref="IWindowApi"/> recording every call.</summary>
public sealed class FakeWindowApi : IWindowApi
{
    public Dictionary<nint, WindowKind> Kinds { get; } = [];
    public Dictionary<nint, Rect> Bounds { get; } = [];
    public HashSet<nint> Visible { get; } = [];
    public HashSet<nint> Minimized { get; } = [];
    public List<nint> Closed { get; } = [];
    public List<nint> Focused { get; } = [];
    public List<nint> HideCalls { get; } = [];
    public List<nint> ShowCalls { get; } = [];

    public nint AddWindow(nint handle, WindowKind kind = WindowKind.Tile, Rect? bounds = null)
    {
        Kinds[handle] = kind;
        Bounds[handle] = bounds ?? new Rect(100, 100, 800, 600);
        Visible.Add(handle);
        return handle;
    }

    public WindowKind Classify(nint handle) => Kinds.GetValueOrDefault(handle, WindowKind.Ignore);
    public string GetTitle(nint handle) => Titles.GetValueOrDefault(handle, $"Window {handle}");
    public Dictionary<nint, string> Processes { get; } = [];
    public Dictionary<nint, string> Classes { get; } = [];
    public Dictionary<nint, string> Titles { get; } = [];

    public string GetProcessName(nint handle) => Processes.GetValueOrDefault(handle, "test");
    public string GetClassName(nint handle) => Classes.GetValueOrDefault(handle, "TestClass");
    public bool IsMinimized(nint handle) => Minimized.Contains(handle);
    public Rect GetBounds(nint handle) => Bounds.GetValueOrDefault(handle);

    public void SetBounds(nint handle, Rect rect) => Bounds[handle] = rect;

    public void Show(nint handle)
    {
        ShowCalls.Add(handle);
        Visible.Add(handle);
    }

    public void Hide(nint handle)
    {
        HideCalls.Add(handle);
        Visible.Remove(handle);
    }

    public void Focus(nint handle) => Focused.Add(handle);
    public void Close(nint handle) => Closed.Add(handle);
    public void Minimize(nint handle) => Minimized.Add(handle);
}
