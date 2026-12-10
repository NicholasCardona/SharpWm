namespace SharpWM.Common;

public enum ContainerType
{
    Root,
    Monitor,
    Workspace,
    Split,
    Window
}

public abstract class Container
{
    public Guid Id { get; } = Guid.NewGuid();
    public ContainerType Type { get; protected init; }
    public Container? Parent { get; set; }
    public List<Container> Children { get; set; } = [];

    public void AddChild(Container child)
    {
        child.Parent?.RemoveChild(child);
        child.Parent = this;
        Children.Add(child);
    }

    public void InsertChild(int index, Container child)
    {
        child.Parent?.RemoveChild(child);
        child.Parent = this;
        Children.Insert(Math.Clamp(index, 0, Children.Count), child);
    }

    public bool RemoveChild(Container child)
    {
        if (!Children.Remove(child)) return false;
        child.Parent = null;
        return true;
    }

    /// <summary>Replaces <paramref name="oldChild"/> with <paramref name="newChild"/> at the same index.</summary>
    public void ReplaceChild(Container oldChild, Container newChild)
    {
        int idx = Children.IndexOf(oldChild);
        if (idx < 0) throw new InvalidOperationException("Container is not a child of this node.");
        newChild.Parent?.RemoveChild(newChild);
        idx = Children.IndexOf(oldChild);
        Children[idx] = newChild;
        newChild.Parent = this;
        oldChild.Parent = null;
    }

    public IEnumerable<Container> Descendants()
    {
        // Depth-first, pre-order: keeps the visual (left→right / top→bottom) order of windows.
        var stack = new Stack<Container>();
        for (int i = Children.Count - 1; i >= 0; i--) stack.Push(Children[i]);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            yield return node;
            for (int i = node.Children.Count - 1; i >= 0; i--) stack.Push(node.Children[i]);
        }
    }
}
