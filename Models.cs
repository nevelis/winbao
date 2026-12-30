using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;

namespace WinBao;

/// <summary>An entry on the home page: a drive, the home folder or a recent folder.</summary>
public sealed class Location
{
    public string Name { get; init; } = "";
    public string Path { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Glyph { get; init; } = "\uE8B7";
    public double Percent { get; init; }
    public string UsageText { get; init; } = "";
    public bool HasUsage { get; init; }
    public Visibility UsageVisibility => HasUsage ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>One visible line of the folder tree.</summary>
public sealed class Row : INotifyPropertyChanged
{
    public Node Node { get; }
    public int Depth { get; }
    bool expanded;

    public Row(Node node, int depth)
    {
        Node = node;
        Depth = depth;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool CanExpand => Node.Children is { Length: > 0 };

    public bool Expanded
    {
        get => expanded;
        set
        {
            expanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Chevron)));
        }
    }

    public Thickness Indent => new(Depth * 16, 0, 0, 0);
    public string Chevron => !CanExpand ? "" : expanded ? "\uE70D" : "\uE76C";
    static readonly Geometry FolderIcon = Frozen(Geometry.Parse("M0,2.5 C0,1.7 0.7,1 1.5,1 L5.5,1 L7.2,3 L14.5,3 C15.3,3 16,3.7 16,4.5 L16,11.5 C16,12.3 15.3,13 14.5,13 L1.5,13 C0.7,13 0,12.3 0,11.5 Z"));
    static readonly Geometry FileIcon = Frozen(Geometry.Parse("M3,0 L10,0 L14,4 L14,14 L3,14 Z M4.2,1.2 L4.2,12.8 L12.8,12.8 L12.8,4.8 L9.2,4.8 L9.2,1.2 Z"));
    static readonly Brush FolderFill = Frozen(new SolidColorBrush(Color.FromRgb(0xE8, 0xB3, 0x39)));
    static readonly Brush FileFill = Frozen(new SolidColorBrush(Color.FromRgb(0x9A, 0xA0, 0xA6)));

    static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    public Geometry Icon => Node.IsDir ? FolderIcon : FileIcon;
    public Brush IconFill => Node.IsDir ? FolderFill : FileFill;
    public string Name => Node.Name;

    public double Percent
    {
        get
        {
            Node? p = Node.Parent;
            if (p == null) return 100;
            return p.Size > 0 ? 100.0 * Node.Size / p.Size : 0;
        }
    }

    public string PercentText => $"{Percent:0.#}%";
    public string SizeText => Format.Size(Node.Size);
    public string ContentsText => Node.IsDir ? Format.Items(Node.Elements) : "";
    public string ModifiedText => Format.Age(Node.MTime);
    public Visibility ErrorVisibility => Node.IsError ? Visibility.Visible : Visibility.Collapsed;

    public string Tip
    {
        get
        {
            string s = $"{Node.FullPath}\nSize on disk: {Format.Size(Node.Alloc)}\nSize: {Format.Size(Node.Apparent)}";
            string date = Format.Date(Node.MTime);
            if (date.Length > 0) s += $"\nModified: {date}";
            return s;
        }
    }
}

/// <summary>A list that can change in bulk and then tell the view to refresh once.</summary>
public sealed class RowList : List<Row>, INotifyCollectionChanged
{
    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public void RaiseReset() =>
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
}
