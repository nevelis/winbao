using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace WinBao;

/// <summary>Shared behaviour of the rings chart and the treemap.</summary>
public abstract class ChartBase : FrameworkElement
{
    protected sealed class Item
    {
        public Node Node = null!;
        public int Depth;
        /// <summary>Position (0..1) inside the chart root, used to pick the hue.</summary>
        public double Mid;
        public Geometry? Geo;
        public Rect R;
        public double A0, A1;
        public bool Leaf;
    }

    /// <summary>True while a scan is running: children are not yet in their final size order.</summary>
    public static bool Live;

    protected readonly List<Item> Items = new();
    protected static readonly Typeface Face = new("Segoe UI");
    protected Brush Fg = Brushes.Black;
    protected bool Dark;
    protected Point Mouse;
    bool dirty = true;
    Node? hovered;

    /// <summary>The folder the chart currently shows.</summary>
    public Node? Current { get; private set; }
    /// <summary>A node to outline (the item selected in the tree).</summary>
    public Node? Selected { get; private set; }
    public int MaxDepth { get; protected set; } = 5;
    protected virtual int DepthLimit => 10;

    public event Action<Node>? Activated;
    public event Action? UpRequested;
    public event Action<Node>? ContextRequested;

    protected ChartBase()
    {
        ClipToBounds = true;
        Focusable = false;
    }

    public void SetCurrent(Node? current, Node? selected)
    {
        Current = current;
        Selected = selected;
        hovered = null;
        Refresh();
    }

    public void Refresh()
    {
        dirty = true;
        InvalidateVisual();
    }

    public void Zoom(int delta)
    {
        int d = Math.Clamp(MaxDepth + delta, 1, DepthLimit);
        if (d == MaxDepth) return;
        MaxDepth = d;
        Refresh();
    }

    protected abstract void Layout(Size size);
    protected abstract Node? HitTestNode(Point p);
    protected virtual void DrawUnder(DrawingContext dc) { }
    protected virtual void DrawOver(DrawingContext dc) { }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        dirty = true;
    }

    protected double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    protected FormattedText Text(string s, double size, Brush brush, double maxWidth = 0, bool bold = false)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, brush, Dpi);
        if (bold) ft.SetFontWeight(FontWeights.SemiBold);
        if (maxWidth > 0)
        {
            ft.MaxTextWidth = maxWidth;
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
        }
        return ft;
    }

    protected static Color Hsv(double h, double s, double v)
    {
        h = (h % 1 + 1) % 1 * 6;
        int i = (int)h;
        double f = h - i, p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
        (double r, double g, double b) = i switch
        {
            0 => (v, t, p),
            1 => (q, v, p),
            2 => (p, v, t),
            3 => (p, q, v),
            4 => (t, p, v),
            _ => (v, p, q),
        };
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    Color ColorFor(Item it, bool hot)
    {
        double s = Math.Max(0.22, 0.66 - 0.08 * it.Depth);
        double v = Dark ? 0.80 : 0.90;
        if (!it.Node.IsDir) { s *= 0.55; v = Dark ? 0.70 : 0.84; }
        if (hot) { s = Math.Max(0.12, s - 0.14); v = 1.0; }
        return Hsv(it.Mid, s, v);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Current == null || ActualWidth < 30 || ActualHeight < 30) return;

        Fg = TextElement.GetForeground(this) ?? Brushes.Black;
        if (Fg is SolidColorBrush scb)
            Dark = (0.299 * scb.Color.R + 0.587 * scb.Color.G + 0.114 * scb.Color.B) > 128;

        if (dirty)
        {
            Items.Clear();
            Layout(RenderSize);
            dirty = false;
        }

        DrawUnder(dc);
        var line = new Pen(new SolidColorBrush(Dark ? Color.FromRgb(0x20, 0x20, 0x20) : Colors.White), 1);
        line.Freeze();
        Item? selectedItem = null;
        foreach (Item it in Items)
        {
            var brush = new SolidColorBrush(ColorFor(it, it.Node == hovered));
            if (it.Geo != null) dc.DrawGeometry(brush, line, it.Geo);
            else dc.DrawRectangle(brush, line, it.R);
            if (it.Node == Selected) selectedItem = it;
        }
        if (selectedItem != null)
        {
            var pen = new Pen(Fg, 2);
            if (selectedItem.Geo != null) dc.DrawGeometry(null, pen, selectedItem.Geo);
            else dc.DrawRectangle(null, pen, selectedItem.R);
        }
        DrawOver(dc);

        if (Items.Count == 0)
        {
            FormattedText ft = Text(Current.Size == 0 ? "This folder is empty" : "Nothing large enough to draw", 14, Fg);
            dc.PushOpacity(0.6);
            dc.DrawText(ft, new Point((ActualWidth - ft.Width) / 2, ActualHeight - ft.Height - 12));
            dc.Pop();
        }
        DrawTip(dc);
    }

    void DrawTip(DrawingContext dc)
    {
        if (hovered == null || Current == null) return;
        double pct = Current.Size > 0 ? 100.0 * hovered.Size / Current.Size : 0;
        string detail = hovered == Current
            ? $"{Format.Size(hovered.Size)}"
            : $"{Format.Size(hovered.Size)}  ·  {pct:0.#}%";
        if (hovered.IsDir) detail += $"  ·  {Format.Items(hovered.Elements)}";
        double maxW = Math.Max(80, Math.Min(360, ActualWidth - 24));
        FormattedText name = Text(hovered.Parent == null ? hovered.Name : hovered.Name, 13, Fg, maxW, true);
        FormattedText info = Text(detail, 12, Fg, maxW);
        double w = Math.Max(name.Width, info.Width) + 16, h = name.Height + info.Height + 12;
        double x = Mouse.X + 16, y = Mouse.Y + 18;
        if (x + w > ActualWidth - 2) x = Mouse.X - w - 8;
        if (y + h > ActualHeight - 2) y = Mouse.Y - h - 8;
        x = Math.Max(2, x);
        y = Math.Max(2, y);
        var bg = new SolidColorBrush(Dark ? Color.FromArgb(0xF2, 0x2B, 0x2B, 0x2B) : Color.FromArgb(0xF2, 0xFF, 0xFF, 0xFF));
        var border = new Pen(new SolidColorBrush(Dark ? Color.FromRgb(0x5A, 0x5A, 0x5A) : Color.FromRgb(0xC8, 0xC8, 0xC8)), 1);
        dc.DrawRoundedRectangle(bg, border, new Rect(x, y, w, h), 5, 5);
        dc.DrawText(name, new Point(x + 8, y + 5));
        dc.DrawText(info, new Point(x + 8, y + 6 + name.Height));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Mouse = e.GetPosition(this);
        Node? n = Current == null ? null : HitTestNode(Mouse);
        if (n != hovered || n != null)
        {
            hovered = n;
            Cursor = n != null && (n != Current || Current?.Parent != null) ? Cursors.Hand : null;
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (hovered != null) { hovered = null; InvalidateVisual(); }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (Current == null) return;
        Node? n = HitTestNode(e.GetPosition(this));
        if (n == null) return;
        if (n == Current) UpRequested?.Invoke();
        else Activated?.Invoke(n);
    }

    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        if (Current == null) return;
        Node n = HitTestNode(e.GetPosition(this)) ?? Current;
        ContextRequested?.Invoke(n);
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Zoom(e.Delta > 0 ? -1 : 1);
        e.Handled = true;
    }
}

/// <summary>Concentric rings: the folder in the middle, each ring one level deeper.</summary>
public sealed class RingsChart : ChartBase
{
    double cx, cy, t;

    protected override void Layout(Size size)
    {
        cx = size.Width / 2;
        cy = size.Height / 2;
        double radius = Math.Max(10, Math.Min(size.Width, size.Height) / 2 - 10);
        t = radius / (MaxDepth + 1);
        Add(Current!, 0, 0, Math.PI * 2);
    }

    void Add(Node n, int depth, double a0, double a1)
    {
        if (n.Children == null || n.Size <= 0 || depth >= MaxDepth) return;
        double span = a1 - a0;
        double rIn = t * (depth + 1), rOut = t * (depth + 2);
        double minSpan = 1.5 / ((rIn + rOut) / 2);
        double a = a0;
        foreach (Node c in n.Children)
        {
            double cs = span * c.Size / n.Size;
            if (cs < minSpan)
            {
                if (!Live) break;
                a += cs;
                continue;
            }
            Items.Add(new Item
            {
                Node = c,
                Depth = depth + 1,
                A0 = a,
                A1 = a + cs,
                Mid = (a + cs / 2) / (Math.PI * 2),
                Geo = Segment(rIn, rOut, a, a + cs),
            });
            Add(c, depth + 1, a, a + cs);
            a += cs;
        }
    }

    Point P(double r, double a) => new(cx + r * Math.Sin(a), cy - r * Math.Cos(a));

    Geometry Segment(double rIn, double rOut, double a0, double a1)
    {
        double span = a1 - a0;
        if (span >= Math.PI * 2 - 1e-4)
        {
            var g = new GeometryGroup { FillRule = FillRule.EvenOdd };
            g.Children.Add(new EllipseGeometry(new Point(cx, cy), rOut, rOut));
            g.Children.Add(new EllipseGeometry(new Point(cx, cy), rIn, rIn));
            g.Freeze();
            return g;
        }
        var sg = new StreamGeometry();
        using (StreamGeometryContext c = sg.Open())
        {
            bool large = span > Math.PI;
            c.BeginFigure(P(rIn, a0), true, true);
            c.LineTo(P(rOut, a0), true, false);
            c.ArcTo(P(rOut, a1), new Size(rOut, rOut), 0, large, SweepDirection.Clockwise, true, false);
            c.LineTo(P(rIn, a1), true, false);
            c.ArcTo(P(rIn, a0), new Size(rIn, rIn), 0, large, SweepDirection.Counterclockwise, true, false);
        }
        sg.Freeze();
        return sg;
    }

    protected override Node? HitTestNode(Point p)
    {
        double dx = p.X - cx, dy = p.Y - cy;
        double r = Math.Sqrt(dx * dx + dy * dy);
        if (t <= 0) return null;
        if (r < t) return Current;
        int d = (int)(r / t);
        double ang = Math.Atan2(dx, -dy);
        if (ang < 0) ang += Math.PI * 2;
        foreach (Item it in Items)
            if (it.Depth == d && ang >= it.A0 && ang < it.A1) return it.Node;
        return null;
    }

    protected override void DrawUnder(DrawingContext dc)
    {
        var fill = new SolidColorBrush(Dark ? Color.FromRgb(0x4A, 0x4A, 0x4E) : Color.FromRgb(0xDE, 0xDD, 0xDA));
        dc.DrawEllipse(fill, null, new Point(cx, cy), t - 1, t - 1);
    }

    protected override void DrawOver(DrawingContext dc)
    {
        Node cur = Current!;
        double maxW = t * 2 - 14;
        if (maxW < 36) return;
        string label = cur.Parent == null ? cur.Name : cur.Name;
        FormattedText name = Text(label, 12.5, Fg, maxW, true);
        FormattedText size = Text(Format.Size(cur.Size), 12, Fg, maxW);
        double h = name.Height + size.Height;
        dc.DrawText(name, new Point(cx - name.Width / 2, cy - h / 2));
        dc.DrawText(size, new Point(cx - size.Width / 2, cy - h / 2 + name.Height));
    }
}

/// <summary>Squarified treemap: every rectangle's area is proportional to its size.</summary>
public sealed class TreemapChart : ChartBase
{
    public TreemapChart() { MaxDepth = 4; }

    protected override void Layout(Size size)
    {
        var r = new Rect(4, 4, Math.Max(0, size.Width - 8), Math.Max(0, size.Height - 8));
        Add(Current!, 0, r, 0, 1);
    }

    /// <summary>Lays out the children of n inside r. Returns true if any child was drawn.</summary>
    bool Add(Node n, int depth, Rect r, double f0, double f1)
    {
        if (n.Children == null || n.Size <= 0 || depth >= MaxDepth) return false;
        if (r.Width < 6 || r.Height < 6) return false;

        double scale = r.Width * r.Height / n.Size;
        var kids = new List<(Node node, double area, double f0, double f1)>();
        double f = f0;
        foreach (Node c in n.Children)
        {
            double area = c.Size * scale;
            double fw = (f1 - f0) * c.Size / n.Size;
            if (area < 9)
            {
                if (!Live) break;
                f += fw;
                continue;
            }
            kids.Add((c, area, f, f + fw));
            f += fw;
        }
        if (kids.Count == 0) return false;
        if (Live) kids.Sort((x, y) => y.area.CompareTo(x.area));

        int i = 0;
        while (i < kids.Count && r.Width > 0.5 && r.Height > 0.5)
        {
            double side = Math.Min(r.Width, r.Height);
            double sum = kids[i].area, min = sum, max = sum;
            double worst = Worst(sum, min, max, side);
            int j = i + 1;
            while (j < kids.Count)
            {
                double a = kids[j].area;
                double w = Worst(sum + a, Math.Min(min, a), max, side);
                if (w > worst) break;
                sum += a;
                min = Math.Min(min, a);
                worst = w;
                j++;
            }

            bool vertical = r.Width >= r.Height;
            double thick = Math.Min(vertical ? r.Width : r.Height, sum / side);
            double pos = vertical ? r.Y : r.X;
            for (int k = i; k < j; k++)
            {
                double len = kids[k].area / thick;
                Rect cr = vertical ? new Rect(r.X, pos, thick, len) : new Rect(pos, r.Y, len, thick);
                pos += len;
                Place(kids[k].node, depth + 1, cr, kids[k].f0, kids[k].f1);
            }
            r = vertical
                ? new Rect(r.X + thick, r.Y, Math.Max(0, r.Width - thick), r.Height)
                : new Rect(r.X, r.Y + thick, r.Width, Math.Max(0, r.Height - thick));
            i = j;
        }
        return true;
    }

    static double Worst(double sum, double min, double max, double side)
    {
        double s2 = side * side, sum2 = sum * sum;
        return Math.Max(s2 * max / sum2, sum2 / (s2 * min));
    }

    void Place(Node n, int depth, Rect r, double f0, double f1)
    {
        if (r.Width < 2 || r.Height < 2) return;
        var it = new Item { Node = n, Depth = depth, R = r, Mid = (f0 + f1) / 2 };
        Items.Add(it);
        Rect inner = r;
        double pad = 3;
        if (r.Width > pad * 2 + 6 && r.Height > pad * 2 + 6) inner.Inflate(-pad, -pad);
        it.Leaf = !Add(n, depth, inner, f0, f1);
    }

    protected override Node? HitTestNode(Point p)
    {
        for (int i = Items.Count - 1; i >= 0; i--)
            if (Items[i].R.Contains(p)) return Items[i].Node;
        return null;
    }

    protected override void DrawOver(DrawingContext dc)
    {
        Brush ink = Brushes.Black;
        foreach (Item it in Items)
        {
            if (!it.Leaf || it.R.Width < 54 || it.R.Height < 20) continue;
            FormattedText name = Text(it.Node.Name, 11.5, ink, it.R.Width - 8);
            dc.PushOpacity(0.8);
            dc.DrawText(name, new Point(it.R.X + 4, it.R.Y + 2));
            if (it.R.Height > 36)
            {
                FormattedText size = Text(Format.Size(it.Node.Size), 11, ink, it.R.Width - 8);
                dc.DrawText(size, new Point(it.R.X + 4, it.R.Y + 2 + name.Height));
            }
            dc.Pop();
        }
    }
}

/// <summary>Small horizontal bar that shows a percentage, coloured by how full it is.</summary>
public sealed class UsageBar : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(UsageBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    static readonly Brush Low = Frozen(0x2E, 0xC2, 0x7E), Mid = Frozen(0xE5, 0xA5, 0x0A), High = Frozen(0xE0, 0x1B, 0x24);

    static Brush Frozen(byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromRgb(r, g, b));
        br.Freeze();
        return br;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double h = Math.Min(8, ActualHeight), y = (ActualHeight - h) / 2, w = ActualWidth;
        if (w <= 0 || h <= 0) return;
        Brush fg = TextElement.GetForeground(this) ?? Brushes.Gray;
        dc.PushOpacity(0.14);
        dc.DrawRoundedRectangle(fg, null, new Rect(0, y, w, h), h / 2, h / 2);
        dc.Pop();
        double v = Math.Clamp(Value, 0, 100);
        if (v <= 0) return;
        double fw = Math.Max(h, w * v / 100);
        Brush fill = v >= 75 ? High : v >= 40 ? Mid : Low;
        dc.DrawRoundedRectangle(fill, null, new Rect(0, y, Math.Min(w, fw), h), h / 2, h / 2);
    }
}
