using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NeiroClean.Core;

namespace NeiroClean.Ui;

/// <summary>Итоги проверки для экрана «Что мы нашли» и для карточки-картинки. Здесь только категории и числа — без путей и имён.</summary>
public sealed class FoundData
{
    public string Disk { get; init; } = "";
    public string DiskFree { get; init; } = "";
    public string TopLabel { get; init; } = "";
    public string TopName { get; init; } = "";
    public long TopSize { get; init; }
    public double TopPercent { get; init; }
    public long CacheSize { get; init; }
    public string CacheNames { get; init; } = "";
    public string ThirdTitle { get; init; } = "";
    public long ThirdSize { get; init; }
    public string ThirdText { get; init; } = "";
    public long Freed { get; set; }
}

/// <summary>Вертикальная картинка 1080×1920 для публикации. Без имени пользователя, путей, названий файлов и миниатюр.</summary>
public static class ResultCard
{
    private const double W = 1080, H = 1920;

    private static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    private static TextBlock T(string text, double size, string color, bool bold = false, string font = "Segoe UI", double top = 0)
        => new()
        {
            Text = text,
            FontSize = size,
            Foreground = B(color),
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            FontFamily = new FontFamily(font),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, top, 0, 0),
        };

    private static Border Card(string label, string title, string size, string sub, bool accent = false)
    {
        var sp = new StackPanel();
        sp.Children.Add(T(label, 24, "#6B7480", false, "Consolas"));
        sp.Children.Add(T(title, 46, "#E8ECEF", true, "Segoe UI", 10));
        if (size.Length > 0) sp.Children.Add(T(size, 96, "#C6FF3D", true, "Consolas", 6));
        if (sub.Length > 0) sp.Children.Add(T(sub, 26, "#B8C0C8", false, "Segoe UI", 8));
        return new Border
        {
            Background = B("#0D0F12"),
            BorderBrush = B(accent ? "#C6FF3D" : "#2A313A"),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(40, 30, 40, 32),
            Margin = new Thickness(0, 28, 0, 0),
            Child = sp,
        };
    }

    public static BitmapSource Render(FoundData d)
    {
        var stack = new StackPanel { Margin = new Thickness(70, 90, 70, 60), Width = W - 140 };

        var head = new TextBlock { FontFamily = new FontFamily("Consolas"), FontSize = 48, FontWeight = FontWeights.Bold, Foreground = B("#E8ECEF") };
        head.Inlines.Add(new System.Windows.Documents.Run("NEIRO"));
        head.Inlines.Add(new System.Windows.Documents.Run("//") { Foreground = B("#C6FF3D") });
        head.Inlines.Add(new System.Windows.Documents.Run("CLEAN"));
        stack.Children.Add(head);
        stack.Children.Add(T("Проверка диска " + d.Disk, 34, "#E8ECEF", true, "Segoe UI", 26));
        stack.Children.Add(T(d.DiskFree, 26, "#6B7480", false, "Segoe UI", 4));

        stack.Children.Add(Card("// ГЛАВНЫЙ ПОТРЕБИТЕЛЬ МЕСТА", d.TopLabel, Fmt.Bytes(d.TopSize), $"{d.TopPercent:0.#}% диска"));
        stack.Children.Add(Card("// ПРОВЕРЕННЫЙ КЭШ — МОЖНО ОЧИСТИТЬ", d.CacheSize > 0 ? "Кэш и временные файлы" : "Проверенный кэш",
            d.CacheSize > 0 ? Fmt.Bytes(d.CacheSize) : "чисто", d.CacheNames));
        if (d.ThirdTitle.Length > 0)
            stack.Children.Add(Card("// ЕЩЁ НАХОДКА", d.ThirdTitle, d.ThirdSize > 0 ? Fmt.Bytes(d.ThirdSize) : "", d.ThirdText));
        if (d.Freed > 0)
            stack.Children.Add(Card("// ОСВОБОЖДЕНО ПОСЛЕ ЧИСТКИ", "Реально стало свободнее", Fmt.Bytes(d.Freed), "Считается отдельно от найденного: занятые файлы пропускаются.", true));

        stack.Children.Add(T("NeiroClean · бесплатно · t.me/neirocexx", 28, "#6B7480", false, "Consolas", 40));

        var root = new Grid { Width = W, Height = H, Background = B("#07080A") };
        root.Children.Add(stack);
        root.Measure(new Size(W, H));
        root.Arrange(new Rect(0, 0, W, H));
        root.UpdateLayout();

        var rtb = new RenderTargetBitmap((int)W, (int)H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(root);
        rtb.Freeze();
        return rtb;
    }
}
