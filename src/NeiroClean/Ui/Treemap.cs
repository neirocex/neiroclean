using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NeiroClean.Core;

namespace NeiroClean.Ui;

/// <summary>Карта диска: каждый прямоугольник — папка или файл, площадь = размер. Два уровня вложенности.</summary>
public sealed class Treemap : FrameworkElement
{
    private sealed record Cell(Rect Rect, Node Node, int Depth);

    private Node? _root;
    private readonly List<Cell> _cells = new();
    private Cell? _hover;
    private readonly System.Windows.Controls.ToolTip _tip = new();

    public event Action<Node>? NodeClicked;
    public event Action<Node>? NodeHovered;

    public Treemap()
    {
        _tip.PlacementTarget = this;
        _tip.Placement = System.Windows.Controls.Primitives.PlacementMode.Relative;
        Cursor = Cursors.Hand;
    }

    public Node? Root
    {
        get => _root;
        set { _root = value; _hover = null; InvalidateVisual(); }
    }

    public static Brush BrushFor(Node n)
    {
        var a = n.IsDir ? FolderKnowledge.For(n.FullPath) : null;
        if (a != null)
        {
            return a.Level switch
            {
                Level.Safe => Frozen(0x7F, 0xB3, 0x2A),
                Level.Careful => Frozen(0xB8, 0x83, 0x34),
                Level.Danger => Frozen(0x8A, 0x3A, 0x3A),
                _ => Frozen(0x34, 0x4B, 0x63),
            };
        }
        if (!n.IsDir)
        {
            return FileKinds.Of(n.Name) switch
            {
                FileKind.Video => Frozen(0x6A, 0x4C, 0x9C),
                FileKind.Photo => Frozen(0x3E, 0x7C, 0x8C),
                FileKind.Music => Frozen(0x8C, 0x4E, 0x7A),
                FileKind.Archive => Frozen(0x7A, 0x6A, 0x3E),
                FileKind.Installer => Frozen(0x4E, 0x6A, 0x8C),
                FileKind.Game => Frozen(0x3E, 0x8C, 0x5E),
                _ => Frozen(0x40, 0x46, 0x50),
            };
        }
        return Frozen(0x34, 0x4B, 0x63);
    }

    private static readonly Dictionary<int, Brush> Cache = new();

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var key = (r << 16) | (g << 8) | b;
        if (Cache.TryGetValue(key, out var br)) return br;
        var s = new SolidColorBrush(Color.FromRgb(r, g, b));
        s.Freeze();
        Cache[key] = s;
        return s;
    }

    protected override void OnRender(DrawingContext dc)
    {
        _cells.Clear();
        var area = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x15, 0x17, 0x1A)), null, area);
        if (_root?.Children == null || _root.Size <= 0 || area.Width < 10 || area.Height < 10) return;

        Layout(_root, area, 0);

        var border = new Pen(new SolidColorBrush(Color.FromRgb(0x0B, 0x0C, 0x0E)), 1);
        border.Freeze();
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        foreach (var c in _cells)
        {
            var brush = BrushFor(c.Node);
            var r = c.Rect;
            if (c.Depth == 1)
            {
                dc.PushOpacity(0.55);
                dc.DrawRectangle(brush, border, r);
                dc.Pop();
            }
            else
            {
                dc.DrawRectangle(brush, border, r);
            }
        }

        // Подписи крупных блоков верхнего уровня
        foreach (var c in _cells.Where(c => c.Depth == 0))
        {
            var r = c.Rect;
            if (r.Width < 70 || r.Height < 34) continue;
            var name = new FormattedText(c.Node.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Semibold"), 12.5, Brushes.White, dpi)
            { MaxTextWidth = Math.Max(1, r.Width - 12), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            var size = new FormattedText(Fmt.Bytes(c.Node.Size), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 11.5, new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF)), dpi)
            { MaxTextWidth = Math.Max(1, r.Width - 12), MaxLineCount = 1 };

            var bg = new Rect(r.X + 4, r.Y + 4, Math.Min(r.Width - 8, Math.Max(name.Width, size.Width) + 12), name.Height + size.Height + 8);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xB0, 0x0B, 0x0C, 0x0E)), null, bg, 4, 4);
            dc.DrawText(name, new Point(r.X + 10, r.Y + 7));
            dc.DrawText(size, new Point(r.X + 10, r.Y + 7 + name.Height));
        }

        if (_hover != null)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xB6, 0xFF, 0x3B)), 2);
            var r = _hover.Rect;
            r.Inflate(-1, -1);
            if (r.Width > 0 && r.Height > 0) dc.DrawRectangle(null, pen, r);
        }
    }

    private void Layout(Node parent, Rect area, int depth)
    {
        var items = parent.Children!.Where(c => c.Size > 0).ToList();
        if (items.Count == 0) return;
        // Мелочь, которую не разглядеть, не рисуем — экономим время
        var total = items.Sum(i => (double)i.Size);
        var minArea = 4.0;
        var scale = area.Width * area.Height / total;
        items = items.Where(i => i.Size * scale >= minArea).ToList();
        if (items.Count == 0) return;
        total = items.Sum(i => (double)i.Size);

        var rects = Squarify(items.Select(i => (double)i.Size).ToList(), area, total);
        for (int i = 0; i < items.Count; i++)
        {
            var n = items[i];
            var r = rects[i];
            if (depth == 0 && n.IsDir && n.Children is { Count: > 0 } && r.Width > 24 && r.Height > 24)
            {
                _cells.Add(new Cell(r, n, 0));
                var inner = r;
                inner.Inflate(-2, -2);
                if (inner.Width > 4 && inner.Height > 4) Layout(n, inner, 1);
            }
            else
            {
                _cells.Add(new Cell(r, n, depth));
            }
        }
    }

    /// <summary>Squarified treemap (Bruls, Huizing, van Wijk) — прямоугольники близки к квадратам.</summary>
    private static List<Rect> Squarify(List<double> sizes, Rect area, double total)
    {
        var result = new List<Rect>(sizes.Count);
        var scale = area.Width * area.Height / total;
        var vals = sizes.Select(s => s * scale).ToList();
        int i = 0;
        var rect = area;
        while (i < vals.Count)
        {
            var side = Math.Min(rect.Width, rect.Height);
            var row = new List<double> { vals[i] };
            int j = i + 1;
            while (j < vals.Count)
            {
                var next = new List<double>(row) { vals[j] };
                if (Worst(next, side) > Worst(row, side)) break;
                row = next;
                j++;
            }
            var sum = row.Sum();
            if (rect.Width >= rect.Height)
            {
                var w = rect.Height > 0 ? sum / rect.Height : 0;
                double y = rect.Y;
                foreach (var v in row)
                {
                    var h = w > 0 ? v / w : 0;
                    result.Add(new Rect(rect.X, y, w, h));
                    y += h;
                }
                rect = new Rect(rect.X + w, rect.Y, Math.Max(0, rect.Width - w), rect.Height);
            }
            else
            {
                var h = rect.Width > 0 ? sum / rect.Width : 0;
                double x = rect.X;
                foreach (var v in row)
                {
                    var w = h > 0 ? v / h : 0;
                    result.Add(new Rect(x, rect.Y, w, h));
                    x += w;
                }
                rect = new Rect(rect.X, rect.Y + h, rect.Width, Math.Max(0, rect.Height - h));
            }
            i = j;
        }
        return result;
    }

    private static double Worst(List<double> row, double side)
    {
        var s = row.Sum();
        if (s <= 0 || side <= 0) return double.MaxValue;
        var max = row.Max();
        var min = row.Min();
        var s2 = s * s;
        var w2 = side * side;
        return Math.Max(w2 * max / s2, s2 / (w2 * min));
    }

    private Cell? HitTest(Point p)
    {
        // Сначала самый глубокий
        Cell? best = null;
        foreach (var c in _cells)
        {
            if (c.Rect.Contains(p) && (best == null || c.Depth > best.Depth)) best = c;
        }
        return best;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        _tip.HorizontalOffset = p.X + 16;
        _tip.VerticalOffset = p.Y + 18;
        var c = HitTest(p);
        if (!ReferenceEquals(c, _hover))
        {
            _hover = c;
            if (c != null)
            {
                var a = c.Node.IsDir ? FolderKnowledge.For(c.Node.FullPath) : null;
                _tip.Content = $"{c.Node.Name}\n{Fmt.Bytes(c.Node.Size)}" + (a != null ? $"\n{a.Title}" : "");
                NodeHovered?.Invoke(c.Node);
            }
            else
            {
                _tip.Content = null;
            }
            _tip.IsOpen = c != null;
            InvalidateVisual();
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = null;
        _tip.IsOpen = false;
        InvalidateVisual();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        var c = HitTest(e.GetPosition(this));
        if (c != null)
        {
            // Клик по вложенному блоку — открываем его папку-родителя верхнего уровня, если это файл
            var target = c.Node.IsDir ? c.Node : c.Node.Parent;
            if (target != null && !ReferenceEquals(target, _root)) NodeClicked?.Invoke(target);
            else if (target != null) NodeClicked?.Invoke(c.Node);
        }
        base.OnMouseLeftButtonUp(e);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }
}
