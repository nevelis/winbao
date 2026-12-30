namespace WinBao;

[Flags]
public enum NodeFlags : byte
{
    None = 0,
    Dir = 1,
    Error = 2,
}

/// <summary>One file or folder in the scanned tree.</summary>
public sealed class Node
{
    /// <summary>When true, sizes are the logical file lengths instead of the space allocated on disk.</summary>
    public static bool UseApparent;

    public string Name = "";
    public Node? Parent;
    /// <summary>Children sorted by size, largest first. Null for files.</summary>
    public Node[]? Children;
    public long Alloc;
    public long Apparent;
    /// <summary>Last modification as a FILETIME; for folders, the newest of everything inside.</summary>
    public long MTime;
    /// <summary>Number of files and folders inside, recursively.</summary>
    public int Elements;
    public NodeFlags Flags;

    public bool IsDir => (Flags & NodeFlags.Dir) != 0;
    public bool IsError => (Flags & NodeFlags.Error) != 0;
    public long Size => UseApparent ? Apparent : Alloc;

    public string FullPath
    {
        get
        {
            if (Parent == null) return Name;
            var parts = new Stack<string>();
            Node n = this;
            while (n.Parent != null) { parts.Push(n.Name); n = n.Parent; }
            var sb = new System.Text.StringBuilder(n.Name);
            foreach (string p in parts)
            {
                if (sb.Length == 0 || sb[^1] != '\\') sb.Append('\\');
                sb.Append(p);
            }
            return sb.ToString();
        }
    }

    public bool IsDescendantOf(Node other)
    {
        for (Node? n = this; n != null; n = n.Parent)
            if (n == other) return true;
        return false;
    }

    public static readonly Comparison<Node> BySizeDesc = (a, b) =>
    {
        int c = b.Size.CompareTo(a.Size);
        return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    };

    /// <summary>Re-sorts the whole subtree by size (needed after the size mode changes).</summary>
    public void SortRecursive()
    {
        if (Children == null) return;
        Array.Sort(Children, BySizeDesc);
        foreach (Node c in Children) c.SortRecursive();
    }

    /// <summary>Detaches this node from its parent and fixes the totals of all ancestors.</summary>
    public void RemoveFromParent()
    {
        Node? p = Parent;
        if (p?.Children == null) return;
        p.Children = Array.FindAll(p.Children, c => c != this);
        int count = IsDir ? Elements + 1 : 1;
        for (Node? a = p; a != null; a = a.Parent)
        {
            a.Alloc -= Alloc;
            a.Apparent -= Apparent;
            a.Elements -= count;
        }
        Parent = null;
    }
}
