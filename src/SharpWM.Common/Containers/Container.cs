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

    /// <summary>
    /// Relative size of this container among its siblings along the parent's
    /// tiling direction (siblings with weight 2 and 1 get 2/3 and 1/3 of the space).
    /// </summary>
    public double Weight { get; set; } = 1.0;

    public void AddChild(Container child)
    {
        child.Parent?.RemoveChild(child);
        child.Weight = AverageWeight();
        child.Parent = this;
        Children.Add(child);
    }

    public void InsertChild(int index, Container child)
    {
        child.Parent?.RemoveChild(child);
        child.Weight = AverageWeight();
        child.Parent = this;
        Children.Insert(Math.Clamp(index, 0, Children.Count), child);
    }

    // A new child gets an "average" share, so it doesn't squash or dominate resized siblings.
    private double AverageWeight() => Children.Count > 0 ? Children.Average(c => c.Weight) : 1.0;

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
        newChild.Weight = oldChild.Weight; // takes over the old child's slot size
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
