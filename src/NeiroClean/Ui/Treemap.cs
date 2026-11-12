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
                Level.Safe => Frozen(0xC6, 0xFF, 0x3D),
                Level.Careful => Frozen(0xFF, 0xB5, 0x47),
                Level.Danger => Frozen(0xFF, 0x3D, 0x6E),
                _ => Frozen(0x4A, 0x7A, 0x9C),
            };
        }
        if (!n.IsDir)
        {
            return FileKinds.Of(n.Name) switch
            {
                FileKind.Video => Frozen(0xA2, 0x6B, 0xFF),
                FileKind.Photo => Frozen(0x3D, 0xF5, 0xFF),
                FileKind.Music => Frozen(0xFF, 0x5C, 0xD6),
                FileKind.Archive => Frozen(0xE8, 0xD4, 0x4D),
                FileKind.Installer => Frozen(0x4D, 0x8D, 0xFF),
                FileKind.Game => Frozen(0x3D, 0xFF, 0x9E),
                _ => Frozen(0x6B, 0x74, 0x80),
            };
        }
        return Frozen(0x4A, 0x7A, 0x9C);
    }

    private static readonly Dictionary<int, Brush> Cache = new();
    private static readonly Dictionary<long, Brush> TintCache = new();
    private static readonly Dictionary<long, Pen> PenCache = new();

    private static long Key(Color c, byte a) => ((long)a << 24) | ((long)c.R << 16) | ((long)c.G << 8) | c.B;

    private static Brush Tint(Color c, byte alpha)
    {
        var k = Key(c, alpha);
        if (TintCache.TryGetValue(k, out var b)) return b;
        var s = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
        s.Freeze();
        return TintCache[k] = s;
    }

    private static Pen PenFor(Color c, byte alpha)
    {
        var k = Key(c, alpha);
        if (PenCache.TryGetValue(k, out var p)) return p;
        var pen = new Pen(Tint(c, alpha), 1);
        pen.Freeze();
        return PenCache[k] = pen;
    }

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
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x0D, 0x0F, 0x12)), null, area);
        if (_root?.Children == null || _root.Size <= 0 || area.Width < 10 || area.Height < 10) return;

        Layout(_root, area, 0);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Неон: полупрозрачная заливка + тонкий светящийся контур
        foreach (var c in _cells)
        {
            var col = ((SolidColorBrush)BrushFor(c.Node)).Color;
            var r = c.Rect;
            r.Inflate(-0.5, -0.5);
            if (r.Width <= 0 || r.Height <= 0) continue;
            var fill = Tint(col, c.Depth == 0 ? (byte)0x2E : (byte)0x40);
            var pen = PenFor(col, c.Depth == 0 ? (byte)0xB0 : (byte)0x55);
            dc.DrawRectangle(fill, pen, r);
        }

        // Подписи крупных блоков верхнего уровня
        var mono = new Typeface(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var monoBold = new Typeface(new FontFamily("Cascadia Mono, Consolas"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        foreach (var c in _cells.Where(c => c.Depth == 0))
        {
            var r = c.Rect;
            if (r.Width < 80 || r.Height < 38) continue;
            var col = ((SolidColorBrush)BrushFor(c.Node)).Color;
            var name = new FormattedText(c.Node.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                monoBold, 12, Brushes.White, dpi)
            { MaxTextWidth = Math.Max(1, r.Width - 16), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            var size = new FormattedText(Fmt.Bytes(c.Node.Size), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                mono, 11, Tint(col, 0xFF), dpi)
            { MaxTextWidth = Math.Max(1, r.Width - 16), MaxLineCount = 1 };

            var bg = new Rect(r.X + 5, r.Y + 5, Math.Min(r.Width - 10, Math.Max(name.Width, size.Width) + 14), name.Height + size.Height + 10);
            dc.DrawRectangle(Tint(Color.FromRgb(0x07, 0x08, 0x0A), 0xD0), null, bg);
            dc.DrawRectangle(Tint(col, 0xFF), null, new Rect(bg.X, bg.Y, 2, bg.Height));
            dc.DrawText(name, new Point(bg.X + 9, bg.Y + 5));
            dc.DrawText(size, new Point(bg.X + 9, bg.Y + 5 + name.Height));
        }

        if (_hover != null)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0xC6, 0xFF, 0x3D)), 2);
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
