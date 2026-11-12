using System.IO;
using System.Collections.Concurrent;

namespace NeiroClean.Core;

/// <summary>Узел дерева диска: папка или файл. Полный путь не храним — экономим память на миллионах файлов.</summary>
public sealed class Node
{
    public string Name { get; init; } = "";
    public Node? Parent { get; init; }
    public bool IsDir { get; init; }
    public long Size { get; set; }
    public long FileCount { get; set; }
    public DateTime Modified { get; init; }
    public List<Node>? Children { get; set; }

    /// <summary>Корень хранит полный путь в Name («C:\»).</summary>
    public string FullPath => Parent == null ? Name : Path.Combine(Parent.FullPath, Name);
}

public sealed class ScanResult
{
    public required Node Root { get; init; }
    public required List<Node> BigFiles { get; init; }
    public required Dictionary<FileKind, long> KindSizes { get; init; }
    public long FileCount { get; init; }
    public TimeSpan Elapsed { get; init; }
}

public sealed class ScanProgress
{
    public long Files;
    public long Bytes;
    public volatile string Current = "";
}

/// <summary>Быстрое сканирование: параллельно по верхним уровням, ссылки-«ярлыки» папок пропускаем (без циклов).</summary>
public static class Scanner
{
    private static readonly EnumerationOptions Options = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        // Скрытые и системные файлы считаем (иначе не видно pagefile, корзины и т. п.), точки повторного анализа — нет
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    public static Task<ScanResult> ScanAsync(string rootPath, ScanProgress progress, CancellationToken ct) =>
        Task.Run(() =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var root = new Node { Name = rootPath, IsDir = true, Modified = DateTime.MinValue };
            ScanDir(root, rootPath, 0, progress, ct);
            ct.ThrowIfCancellationRequested();

            var big = new List<Node>();
            var kinds = new Dictionary<FileKind, long>();
            Collect(root, big, kinds);
            big.Sort((a, b) => b.Size.CompareTo(a.Size));
            if (big.Count > 200) big.RemoveRange(200, big.Count - 200);

            return new ScanResult
            {
                Root = root,
                BigFiles = big,
                KindSizes = kinds,
                FileCount = root.FileCount,
                Elapsed = sw.Elapsed,
            };
        }, ct);

    private static void ScanDir(Node node, string path, int depth, ScanProgress progress, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return;
        progress.Current = path;
        var children = new List<Node>();
        var subdirs = new List<(Node node, string path)>();
        try
        {
            foreach (var fsi in new DirectoryInfo(path).EnumerateFileSystemInfos("*", Options))
            {
                if (fsi is DirectoryInfo)
                {
                    var d = new Node { Name = fsi.Name, Parent = node, IsDir = true, Modified = SafeTime(fsi) };
                    children.Add(d);
                    subdirs.Add((d, fsi.FullName));
                }
                else if (fsi is FileInfo fi)
                {
                    long len;
                    try { len = fi.Length; } catch { len = 0; }
                    children.Add(new Node { Name = fi.Name, Parent = node, IsDir = false, Size = len, FileCount = 1, Modified = SafeTime(fi) });
                    Interlocked.Increment(ref progress.Files);
                    Interlocked.Add(ref progress.Bytes, len);
                }
            }
        }
        catch
        {
            // Нет доступа или папка исчезла — просто пропускаем
        }

        if (depth < 3 && subdirs.Count > 1)
        {
            Parallel.ForEach(subdirs, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount },
                s => ScanDir(s.node, s.path, depth + 1, progress, ct));
        }
        else
        {
            foreach (var s in subdirs) ScanDir(s.node, s.path, depth + 1, progress, ct);
        }

        long size = 0, files = 0;
        foreach (var c in children)
        {
            size += c.Size;
            files += c.IsDir ? c.FileCount : 1;
        }
        node.Size = size;
        node.FileCount = files;
        children.Sort((a, b) => b.Size.CompareTo(a.Size));
        node.Children = children;
    }

    private static DateTime SafeTime(FileSystemInfo f)
    {
        try { return f.LastWriteTime; } catch { return DateTime.MinValue; }
    }

    private static void Collect(Node node, List<Node> big, Dictionary<FileKind, long> kinds)
    {
        if (node.Children == null) return;
        foreach (var c in node.Children)
        {
            if (c.IsDir)
            {
                Collect(c, big, kinds);
            }
            else
            {
                if (c.Size >= 50L * 1024 * 1024) big.Add(c);
                var k = FileKinds.Of(c.Name);
                kinds[k] = kinds.GetValueOrDefault(k) + c.Size;
            }
        }
    }
}

public enum FileKind { Video, Photo, Music, Archive, Installer, Document, Game, Program, System, Other }

public static class FileKinds
{
    private static readonly Dictionary<string, FileKind> Map = new(StringComparer.OrdinalIgnoreCase);

    static FileKinds()
    {
        void Add(FileKind k, params string[] exts) { foreach (var e in exts) Map[e] = k; }
        Add(FileKind.Video, ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".m4v", ".ts", ".3gp");
        Add(FileKind.Photo, ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".tif", ".tiff", ".raw", ".cr2", ".nef", ".psd", ".svg");
        Add(FileKind.Music, ".mp3", ".flac", ".wav", ".aac", ".ogg", ".m4a", ".wma", ".opus");
        Add(FileKind.Archive, ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".iso", ".img");
        Add(FileKind.Installer, ".exe", ".msi", ".msix", ".appx", ".apk");
        Add(FileKind.Document, ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".odt", ".rtf", ".djvu", ".epub", ".fb2");
        Add(FileKind.Game, ".pak", ".vpk", ".bundle", ".assets", ".ucas", ".utoc", ".forge", ".wad", ".bsa", ".ba2");
        Add(FileKind.Program, ".dll", ".sys", ".so", ".jar", ".pyd", ".node");
        Add(FileKind.System, ".dmp", ".etl", ".log", ".tmp", ".cab", ".esd", ".wim", ".vhd", ".vhdx", ".db", ".dat", ".blf", ".regtrans-ms", ".msp");
    }

    public static FileKind Of(string name) => Map.GetValueOrDefault(Path.GetExtension(name), FileKind.Other);

    public static string Title(FileKind k) => k switch
    {
        FileKind.Video => "Видео",
        FileKind.Photo => "Фото и картинки",
        FileKind.Music => "Музыка и звук",
        FileKind.Archive => "Архивы и образы дисков",
        FileKind.Installer => "Программы и установщики (.exe, .msi)",
        FileKind.Document => "Документы",
        FileKind.Game => "Файлы игр",
        FileKind.Program => "Библиотеки программ",
        FileKind.System => "Служебные, логи, кэш",
        _ => "Прочее",
    };
}

public static class Fmt
{
    public static string Bytes(long b)
    {
        string[] u = { "Б", "КБ", "МБ", "ГБ", "ТБ" };
        double v = b;
        int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{b} {u[0]}" : v >= 100 ? $"{v:0} {u[i]}" : $"{v:0.#} {u[i]}";
    }

    public static string Count(long n) => n.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
}
