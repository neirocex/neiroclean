using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NeiroClean.Core;
using NeiroClean.Ui;
using License = NeiroClean.Core.License;

namespace NeiroClean;

public partial class MainWindow : Window
{
    private static readonly Brush LimeB = Br(0xC6, 0xFF, 0x3D);
    private static readonly Brush AmberB = Br(0xFF, 0xB5, 0x47);
    private static readonly Brush RedB = Br(0xFF, 0x3D, 0x6E);
    private static readonly Brush GrayB = Br(0x4A, 0x7A, 0x9C);

    private ScanResult? _result;
    private Node? _current;
    private CancellationTokenSource? _scanCts;
    private readonly List<CatItem> _cats = new();
    private bool _cleanMeasured;

    public MainWindow()
    {
        InitializeComponent();
        Map.NodeClicked += OnMapClick;
        SourceInitialized += (_, _) => DarkTitleBar();
        Loaded += (_, _) =>
        {
            LoadDrives();
            Cleaner.Log("Запуск NeiroClean " + License.AppVersion.ToString(3));
            License.Load();
            UpdateAccount();
            _ = RefreshLoop();
        };
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Тёмная рамка окна Windows 10/11.</summary>
    private void DarkTitleBar()
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            int on = 1;
            if (DwmSetWindowAttribute(h, 20, ref on, sizeof(int)) != 0) DwmSetWindowAttribute(h, 19, ref on, sizeof(int));
            int caption = 0x000A0807; // цвет заголовка (Windows 11), формат 0x00BBGGRR
            DwmSetWindowAttribute(h, 35, ref caption, sizeof(int));
        }
        catch { }
    }

    private static Brush Br(byte r, byte g, byte b)
    {
        var s = new SolidColorBrush(Color.FromRgb(r, g, b));
        s.Freeze();
        return s;
    }

    public static Brush DotFor(Level? l) => l switch
    {
        Level.Safe => LimeB,
        Level.Careful => AmberB,
        Level.Danger => RedB,
        _ => GrayB,
    };

    private static string LevelText(Level? l) => l switch
    {
        Level.Safe => "  SAFE · можно чистить",
        Level.Careful => "  CAUTION · проверь сам",
        Level.Danger => "  DANGER · не трогать",
        _ => "  UNKNOWN · неизвестно",
    };

    // ================= Навигация =================

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (PageAnalyze == null || PageBattery == null || PageFound == null) return;
        PageFound.Visibility = NavFound.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageBattery.Visibility = NavBattery.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageAnalyze.Visibility = NavAnalyze.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageClean.Visibility = NavClean.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageBig.Visibility = NavBig.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PageKinds.Visibility = NavKinds.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavClean.IsChecked == true && !_cleanMeasured) _ = MeasureCleanup();
    }

    private void OnTelegram(object sender, RoutedEventArgs e) => Shell("https://t.me/neirocexx");

    private static void Shell(string target, string? args = null)
    {
        try { Process.Start(new ProcessStartInfo(target, args ?? "") { UseShellExecute = true }); } catch { }
    }

    // ================= Диски =================

    private void LoadDrives()
    {
        var list = new List<DriveItem>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable)) continue;
                var used = d.TotalSize - d.TotalFreeSpace;
                var frac = d.TotalSize > 0 ? (double)used / d.TotalSize : 0;
                var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? (d.DriveType == DriveType.Removable ? "Флешка" : "Диск") : d.VolumeLabel;
                list.Add(new DriveItem
                {
                    Root = d.RootDirectory.FullName,
                    Title = $"{d.Name.TrimEnd('\\')}  {label}",
                    FreeText = $"свободно {Fmt.Bytes(d.AvailableFreeSpace)} из {Fmt.Bytes(d.TotalSize)}",
                    BarWidth = 210 * frac,
                    BarBrush = frac > 0.9 ? RedB : frac > 0.75 ? AmberB : LimeB,
                });
            }
            catch { }
        }
        Drives.ItemsSource = list;

        var sys = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
        try
        {
            var di = new DriveInfo(sys);
            FreeText.Text = $"SYS {sys.TrimEnd('\\')} · свободно {Fmt.Bytes(di.AvailableFreeSpace)}";
        }
        catch { }
    }

    private async void OnDriveClick(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).Tag is not DriveItem d) return;
        await Scan(d.Root);
    }

    // ================= Сканирование =================

    private async Task Scan(string root)
    {
        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        var ct = _scanCts.Token;
        var progress = new ScanProgress();

        Drives.IsEnabled = false;
        StopBtn.Visibility = Visibility.Visible;
        UpBtn.IsEnabled = false;
        PathText.Text = $"Сканирую {root}…";
        MapHint.Visibility = Visibility.Visible;
        MapHint.Text = "Сканирую… обычно это 10–60 секунд.";
        Map.Root = null;
        Items.ItemsSource = null;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        timer.Tick += (_, _) =>
        {
            StatusText.Text = $"Найдено {Fmt.Count(Interlocked.Read(ref progress.Files))} файлов · {Fmt.Bytes(Interlocked.Read(ref progress.Bytes))} · {progress.Current}";
            // На экране «Что мы нашли» путь не показываем — только счётчики
            if (!FindBtn.IsEnabled)
                FoundStatus.Text = $"Сканирую… найдено {Fmt.Count(Interlocked.Read(ref progress.Files))} файлов · {Fmt.Bytes(Interlocked.Read(ref progress.Bytes))}";
        };
        timer.Start();

        try
        {
            _result = await Scanner.ScanAsync(root, progress, ct);
            Cleaner.Log($"Скан {root}: {Fmt.Count(_result.FileCount)} файлов, {Fmt.Bytes(_result.Root.Size)}, {_result.Elapsed.TotalSeconds:0.0} с");
            MapHint.Visibility = Visibility.Collapsed;
            ShowNode(_result.Root);
            FillBig();
            FillKinds();
        }
        catch (OperationCanceledException)
        {
            PathText.Text = "Сканирование остановлено";
            StatusText.Text = "";
            MapHint.Text = "Выбери диск, чтобы начать заново.";
        }
        finally
        {
            timer.Stop();
            Drives.IsEnabled = true;
            StopBtn.Visibility = Visibility.Collapsed;
        }
    }

    private void OnStop(object sender, RoutedEventArgs e) => _scanCts?.Cancel();

    private void ShowNode(Node node)
    {
        _current = node;
        Map.Root = node;
        PathText.Text = node.FullPath;
        UpBtn.IsEnabled = node.Parent != null;
        var advice = node.Parent != null ? FolderKnowledge.For(node.FullPath) : null;
        StatusText.Text = $"{Fmt.Bytes(node.Size)} · {Fmt.Count(node.FileCount)} файлов" +
                          (_result != null && node.Parent == null ? $" · просканировано за {_result.Elapsed.TotalSeconds:0.0} с" : "") +
                          (advice != null ? $" · {advice.Title}" : "");

        var rows = new List<RowItem>();
        var children = node.Children ?? new List<Node>();
        var max = children.Count > 0 ? Math.Max(1, children[0].Size) : 1;
        foreach (var c in children.Take(1000))
        {
            var a = FolderKnowledge.For(c.FullPath);
            rows.Add(new RowItem
            {
                Node = c,
                Name = c.Name,
                Icon = c.IsDir ? "▸" : "·",
                Hint = a?.Title ?? (c.IsDir ? $"{Fmt.Count(c.FileCount)} файлов" : FileKinds.Title(FileKinds.Of(c.Name))),
                Dot = DotFor(a?.Level),
                BarWidth = 100.0 * c.Size / max,
                SizeText = Fmt.Bytes(c.Size),
                PercentText = node.Size > 0 ? $"{100.0 * c.Size / node.Size:0.#}%" : "",
            });
        }
        Items.ItemsSource = rows;
        ShowAdvice(null);
    }

    private void OnUp(object sender, RoutedEventArgs e)
    {
        if (_current?.Parent != null) ShowNode(_current.Parent);
    }

    private void OnMapClick(Node n)
    {
        if (n.IsDir)
        {
            ShowNode(n);
        }
        else if (Items.ItemsSource is List<RowItem> rows)
        {
            var row = rows.FirstOrDefault(r => ReferenceEquals(r.Node, n));
            if (row != null)
            {
                Items.SelectedItem = row;
                Items.ScrollIntoView(row);
            }
        }
    }

    private void OnItemOpen(object sender, MouseButtonEventArgs e)
    {
        if (Items.SelectedItem is RowItem { Node.IsDir: true } r) ShowNode(r.Node);
    }

    private void OnItemSelected(object sender, SelectionChangedEventArgs e) =>
        ShowAdvice((Items.SelectedItem as RowItem)?.Node);

    private void ShowAdvice(Node? n)
    {
        if (n == null)
        {
            AdviceDot.Fill = GrayB;
            AdviceLevel.Text = "  ожидание";
            AdviceTitle.Text = "Выбери папку или файл в списке";
            AdviceSize.Text = "";
            AdviceText.Text = "NeiroClean подскажет, что это и можно ли это удалять. Двойной клик по папке — зайти внутрь.";
            OpenBtn.IsEnabled = DeleteBtn.IsEnabled = false;
            return;
        }

        var a = FolderKnowledge.For(n.FullPath);
        AdviceDot.Fill = DotFor(a?.Level);
        AdviceLevel.Text = LevelText(a?.Level);
        AdviceTitle.Text = a != null && n.IsDir ? $"{n.Name} — {a.Title}" : n.Name;
        AdviceSize.Text = $"{Fmt.Bytes(n.Size)}" + (n.IsDir ? $" · {Fmt.Count(n.FileCount)} файлов" : "") +
                          (n.Modified > DateTime.MinValue ? $" · изменён {n.Modified:dd.MM.yyyy}" : "");
        AdviceText.Text = a?.Text ?? (n.IsDir
            ? "NeiroClean не знает эту папку. Чаще всего она принадлежит какой-то программе. Если не уверен — не удаляй, а посмотри, что внутри."
            : UnknownFileText(n));
        OpenBtn.IsEnabled = true;
        if (IsInstalledProgram(n))
        {
            DeleteBtn.Content = "УДАЛИТЬ ПРАВИЛЬНО → ПРИЛОЖЕНИЯ";
            DeleteBtn.IsEnabled = true;
            AdviceText.Text = "Это установленная программа или игра. Удалять папкой нельзя — останутся «хвосты», и лаунчер будет думать, что игра всё ещё стоит.\n\nНажми кнопку ниже: откроются «Приложения» Windows — найди там программу и нажми «Удалить». Если игра из Steam, Epic или Rockstar Launcher — удаляй через лаунчер.";
        }
        else
        {
            DeleteBtn.Content = "УДАЛИТЬ В КОРЗИНУ";
            DeleteBtn.IsEnabled = a?.Level != Level.Danger && n.Parent != null;
        }
    }

    private static string UnknownFileText(Node n) => FileKinds.Of(n.Name) switch
    {
        FileKind.Video => "Видеофайл. Если уже посмотрел или есть копия — можно удалить.",
        FileKind.Archive => "Архив или образ диска. Часто это скачанный и уже распакованный архив — тогда он не нужен.",
        FileKind.Installer => "Установщик или программа. Если файл лежит в «Загрузках» и программа уже установлена — его можно удалить.",
        FileKind.Program => "Часть программы. Не удаляй — программа может перестать запускаться.",
        FileKind.System => "Служебный файл. Без понимания, чей он, лучше не трогать.",
        _ => "Если знаешь, что это за файл и он не нужен — можно удалить в корзину.",
    };

    private void OnOpenExplorer(object sender, RoutedEventArgs e)
    {
        if ((Items.SelectedItem as RowItem)?.Node is { } n) Reveal(n.FullPath);
    }

    private static void Reveal(string path)
    {
        try { Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
    }

    /// <summary>Папка программы внутри Program Files (но не сама Program Files и не служебные папки Windows).</summary>
    private static bool IsInstalledProgram(Node n)
    {
        if (!n.IsDir || n.Parent == null) return false;
        var path = n.FullPath.TrimEnd('\\');
        foreach (var pf in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 })
        {
            if (string.IsNullOrEmpty(pf)) continue;
            if (path.StartsWith(pf + "\\", StringComparison.OrdinalIgnoreCase))
            {
                var rest = path.Substring(pf.Length + 1);
                var first = rest.Split('\\')[0];
                string[] system = { "Windows Defender", "Windows NT", "WindowsApps", "Common Files", "Microsoft.NET", "Internet Explorer", "Windows Mail", "Windows Media Player", "Windows Photo Viewer", "Windows Sidebar", "WindowsPowerShell", "ModifiableWindowsApps", "Reference Assemblies", "MSBuild", "dotnet" };
                return !system.Contains(first, StringComparer.OrdinalIgnoreCase);
            }
        }
        return false;
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if ((Items.SelectedItem as RowItem)?.Node is not { } n) return;
        if (IsInstalledProgram(n))
        {
            Shell("ms-settings:appsfeatures");
            return;
        }
        if (!await EnsureAccess("Удаление — для подписчиков Нейроцеха")) return;
        if (DeleteToBin(n)) ShowNode(_current!);
    }

    /// <summary>Удаление только в корзину, с понятным подтверждением.</summary>
    private bool DeleteToBin(Node n)
    {
        var path = n.FullPath;
        var a = FolderKnowledge.For(path);
        if (a?.Level == Level.Danger)
        {
            MessageBox.Show(this, $"«{n.Name}» — {a.Title}.\n\n{a.Text}", "NeiroClean: это лучше не трогать", MessageBoxButton.OK, MessageBoxImage.Stop);
            return false;
        }

        var warn = a?.Level switch
        {
            Level.Safe => "Это безопасно.",
            Level.Careful => "Убедись, что тебе это не нужно.",
            _ => "NeiroClean не знает, что это. Удаляй, только если уверен.",
        };
        var q = $"Отправить в корзину «{n.Name}» ({Fmt.Bytes(n.Size)})?\n\n{warn}\nЕсли передумаешь — файл можно вернуть из корзины.\nМесто освободится, когда очистишь корзину.";
        if (MessageBox.Show(this, q, "NeiroClean", MessageBoxButton.YesNo, a?.Level == Level.Safe ? MessageBoxImage.Question : MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return false;

        Cleaner.SendToRecycleBin(path);
        if (File.Exists(path) || Directory.Exists(path))
        {
            MessageBox.Show(this, "Не получилось удалить полностью — часть файлов занята другой программой. Закрой её и попробуй ещё раз.", "NeiroClean");
            return false;
        }

        // Убираем из дерева и пересчитываем размеры вверх
        n.Parent?.Children?.Remove(n);
        for (var p = n.Parent; p != null; p = p.Parent)
        {
            p.Size -= n.Size;
            p.FileCount -= n.IsDir ? n.FileCount : 1;
        }
        _result?.BigFiles.RemoveAll(b => ReferenceEquals(b, n) || IsInside(b, n));
        FillBig();
        LoadDrives();
        return true;
    }

    private static bool IsInside(Node child, Node ancestor)
    {
        for (var p = child.Parent; p != null; p = p.Parent)
            if (ReferenceEquals(p, ancestor)) return true;
        return false;
    }

    // ================= Большие файлы =================

    private void FillBig()
    {
        if (_result == null) return;
        BigHint.Text = _result.BigFiles.Count == 0
            ? "Файлов больше 50 МБ не найдено."
            : $"Файлы больше 50 МБ на {_result.Root.Name} — {_result.BigFiles.Count} шт., вместе {Fmt.Bytes(_result.BigFiles.Sum(b => b.Size))}. Двойной клик — показать в проводнике.";
        BigList.ItemsSource = _result.BigFiles.Select(b =>
        {
            var a = FolderKnowledge.For(b.FullPath);
            return new BigItem
            {
                Node = b,
                Name = b.Name,
                Hint = b.Parent?.FullPath ?? "",
                DateText = b.Modified > DateTime.MinValue ? b.Modified.ToString("dd.MM.yyyy") : "",
                SizeText = Fmt.Bytes(b.Size),
                Dot = DotFor(a?.Level),
            };
        }).ToList();
    }

    private void OnBigSelected(object sender, SelectionChangedEventArgs e)
    {
        var n = (BigList.SelectedItem as BigItem)?.Node;
        BigOpenBtn.IsEnabled = n != null;
        if (n == null)
        {
            BigDeleteBtn.IsEnabled = false;
            BigAdvice.Text = "";
            return;
        }
        var a = FolderKnowledge.For(n.FullPath);
        BigDeleteBtn.IsEnabled = a?.Level != Level.Danger;
        BigAdvice.Text = a != null ? $"{LevelText(a.Level).Trim()}: {a.Title}" : UnknownFileText(n);
    }

    private void OnBigOpen(object sender, MouseButtonEventArgs e)
    {
        if ((BigList.SelectedItem as BigItem)?.Node is { } n) Reveal(n.FullPath);
    }

    private void OnBigExplorer(object sender, RoutedEventArgs e) => OnBigOpen(sender, null!);

    private async void OnBigDelete(object sender, RoutedEventArgs e)
    {
        if ((BigList.SelectedItem as BigItem)?.Node is not { } n) return;
        if (!await EnsureAccess("Удаление — для подписчиков Нейроцеха")) return;
        if (DeleteToBin(n) && _current != null) ShowNode(_current);
    }

    // ================= Аккаунт и доступ =================

    private TaskCompletionSource<bool>? _gateTcs;
    private CancellationTokenSource? _gateCts;
    private string? _gateUrl;

    private void UpdateAccount()
    {
        var l = License.Current;
        if (l != null)
        {
            AccountDot.Fill = LimeB;
            AccountText.Text = $"  {(l.IsPro ? "PRO" : "FREE")} · {l.Name}";
            AccountLink.Inlines.Clear();
            AccountLink.Inlines.Add("→ мои компьютеры");
        }
        else
        {
            AccountDot.Fill = GrayB;
            AccountText.Text = "  не активировано";
            AccountLink.Inlines.Clear();
            AccountLink.Inlines.Add("→ войти через Telegram");
        }
        UpdateBtn.Visibility = License.UpdateAvailable ? Visibility.Visible : Visibility.Collapsed;
        if (License.UpdateAvailable) UpdateBtn.Content = $"↑ ВЕРСИЯ {License.LatestVersion}";
    }

    private async Task RefreshLoop()
    {
        while (true)
        {
            if (File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeiroClean", "license.dat")))
            {
                var r = await License.RefreshAsync();
                Cleaner.Log("Проверка подписки: " + r);
                if (r == License.RefreshResult.NoSubscription)
                {
                    MessageBox.Show(this,
                        "Похоже, ты отписался от канала @neirocexx — чистка в NeiroClean отключена.\n\nПодпишись снова и нажми «Войти через Telegram».",
                        "NeiroClean", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else if (r == License.RefreshResult.Offline && License.Current == null)
                {
                    // Ключ истёк, а сервер недоступен — просто попросим войти при следующей чистке
                }
                UpdateAccount();
            }
            await Task.Delay(TimeSpan.FromHours(6));
        }
    }

    /// <summary>Есть доступ — сразу true. Нет — показываем вход через Telegram и ждём.</summary>
    private Task<bool> EnsureAccess(string title)
    {
        if (License.Current != null) return Task.FromResult(true);
        GateTitle.Text = title;
        GateStatus.Text = "";
        GateLinkLine.Visibility = Visibility.Collapsed;
        GateBtn.IsEnabled = true;
        Gate.Visibility = Visibility.Visible;
        _gateTcs = new TaskCompletionSource<bool>();
        return _gateTcs.Task;
    }

    private async void OnGateLogin(object sender, RoutedEventArgs e)
    {
        GateBtn.IsEnabled = false;
        GateStatus.Text = "Связываюсь с сервером…";
        try
        {
            var start = await License.BeginAsync();
            if (start == null) throw new Exception("сервер не ответил");
            _gateUrl = start.Url;
            Shell(start.Url);
            GateStatus.Text = "Открыл Telegram. Нажми «Запустить» в боте — программа активируется сама.";
            GateLinkLine.Visibility = Visibility.Visible;

            _gateCts?.Cancel();
            _gateCts = new CancellationTokenSource(TimeSpan.FromMinutes(15));
            var ok = await License.WaitAsync(start.Code, _gateCts.Token);
            if (ok)
            {
                Cleaner.Log("Активировано: " + License.Current?.Name);
                UpdateAccount();
                Gate.Visibility = Visibility.Collapsed;
                _gateTcs?.TrySetResult(true);
                _gateTcs = null;
            }
            else if (Gate.Visibility == Visibility.Visible)
            {
                GateStatus.Text = "Время ожидания вышло. Нажми «Войти через Telegram» ещё раз.";
                GateBtn.IsEnabled = true;
            }
        }
        catch (Exception ex)
        {
            Cleaner.Log("Вход: " + ex.Message);
            GateStatus.Text = "Не удалось связаться с сервером. Проверь интернет и попробуй ещё раз.";
            GateBtn.IsEnabled = true;
        }
    }

    private void OnGateLink(object sender, RoutedEventArgs e)
    {
        if (_gateUrl == null) return;
        try { Clipboard.SetText(_gateUrl); } catch { }
        Shell(_gateUrl);
        GateStatus.Text = "Ссылка скопирована — вставь её в Telegram, если он не открылся сам.";
    }

    private void OnGateClose(object sender, RoutedEventArgs e)
    {
        _gateCts?.Cancel();
        Gate.Visibility = Visibility.Collapsed;
        _gateTcs?.TrySetResult(License.Current != null);
        _gateTcs = null;
    }

    private async void OnAccount(object sender, RoutedEventArgs e)
    {
        if (License.Current != null)
        {
            Shell("https://t.me/vrekki_bot");
            MessageBox.Show(this, "В боте напиши /devices — там список твоих компьютеров.", "NeiroClean");
            return;
        }
        await EnsureAccess("Вход в NeiroClean");
        UpdateAccount();
    }

    private void OnUpdate(object sender, RoutedEventArgs e) => Shell(License.BotUrl);

    // ================= Типы файлов =================

    private void FillKinds()
    {
        if (_result == null) return;
        var total = Math.Max(1, _result.KindSizes.Values.Sum());
        var max = Math.Max(1, _result.KindSizes.Values.DefaultIfEmpty(0).Max());
        KindsHint.Text = $"Диск {_result.Root.Name}: {Fmt.Bytes(_result.Root.Size)} в {Fmt.Count(_result.FileCount)} файлах";
        KindsList.ItemsSource = _result.KindSizes.OrderByDescending(k => k.Value).Select(k => new KindItem
        {
            Title = FileKinds.Title(k.Key),
            Brush = Treemap.BrushFor(new Node { Name = "x" + ExtFor(k.Key) }),
            BarWidth = 400.0 * k.Value / max,
            SizeText = Fmt.Bytes(k.Value),
            PercentText = $"{100.0 * k.Value / total:0.#}%",
        }).ToList();
    }

    private static string ExtFor(FileKind k) => k switch
    {
        FileKind.Video => ".mp4",
        FileKind.Photo => ".jpg",
        FileKind.Music => ".mp3",
        FileKind.Archive => ".zip",
        FileKind.Installer => ".exe",
        FileKind.Game => ".pak",
        _ => ".bin",
    };

    // ================= Чистка =================

    private async Task MeasureCleanup()
    {
        _cleanMeasured = true;
        CleanBtn.IsEnabled = false;
        CleanTotal.Text = "Считаю, сколько можно освободить…";
        _cats.Clear();
        foreach (var c in Cleaner.Categories())
        {
            _cats.Add(new CatItem
            {
                Category = c,
                Title = c.Title,
                Description = c.Description,
                Dot = DotFor(c.Level),
                Checked = c.Default,
                SizeText = "…",
            });
        }
        Cats.ItemsSource = null;
        Cats.ItemsSource = _cats;

        await Task.WhenAll(_cats.Select(async item =>
        {
            long size;
            try { size = await Task.Run(item.Category.Measure); } catch { size = 0; }
            item.Size = size;
            item.SizeText = size < 0 ? "до неск. ГБ" : Fmt.Bytes(size);
            var running = item.Category.MustBeClosed.Length > 0 && Cleaner.AnyRunning(item.Category.MustBeClosed);
            item.Note = running ? "Программа сейчас открыта — закрой её, иначе эта часть будет пропущена." : "";
            if (size == 0)
            {
                item.Checked = false;
                item.Enabled = false;
                item.SizeText = "чисто";
            }
        }));
        UpdateTotal();
    }

    private void OnCatToggle(object sender, RoutedEventArgs e) => UpdateTotal();

    private void UpdateTotal()
    {
        var sel = _cats.Where(c => c.Checked && c.Enabled).ToList();
        var sum = sel.Where(c => c.Size > 0).Sum(c => c.Size);
        var unknown = sel.Any(c => c.Size < 0);
        CleanTotal.Text = sel.Count == 0
            ? "Нечего чистить — выбери хотя бы один пункт"
            : $"Можно освободить {Fmt.Bytes(sum)}" + (unknown ? " + очистка компонентов" : "");
        CleanBtn.IsEnabled = sel.Count > 0;
    }

    private async void OnClean(object sender, RoutedEventArgs e)
    {
        var sel = _cats.Where(c => c.Checked && c.Enabled).ToList();
        if (sel.Count == 0) return;
        if (!await EnsureAccess("Чистка — для подписчиков Нейроцеха")) return;

        var hiber = sel.FirstOrDefault(c => c.Category.Id == "hiber");
        if (hiber != null && MessageBox.Show(this,
                "Отключить гибернацию? Ноутбук перестанет уходить в гибернацию, и выключится «быстрый запуск». Вернуть можно командой powercfg /h on.",
                "NeiroClean", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            sel.Remove(hiber);
        }

        var bin = sel.FirstOrDefault(c => c.Category.Id == "recycle");
        if (bin != null && MessageBox.Show(this,
                $"Очистить корзину ({bin.SizeText})?\n\nФайлы из корзины удалятся навсегда — вернуть их будет нельзя. Если не уверен, сначала загляни в корзину.",
                "NeiroClean", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            sel.Remove(bin);
        }
        if (sel.Count == 0) return;

        Busy.Visibility = Visibility.Visible;
        BusyTitle.Text = "Чищу…";
        var lines = new List<string>();
        void Log(string s)
        {
            Cleaner.Log(s);
        }

        var sysRoot = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var freeBefore = Cleaner.FreeSpace(sysRoot);
        long freed = 0;

        if (RestorePoint.IsChecked == true)
        {
            BusyText.Text = "Создаю точку восстановления Windows…\nЭто может занять минуту.";
            var rp = await Task.Run(() => Cleaner.CreateRestorePoint(Log));
            Log(rp == 1 ? "Точка восстановления создана"
                : rp == 0 ? "Новая точка не создана: Windows обычно создаёт их не чаще раза в сутки или защита системы отключена — продолжаю"
                : "Точку восстановления создать не удалось — продолжаю");
        }

        foreach (var item in sel)
        {
            var c = item.Category;
            if (c.MustBeClosed.Length > 0 && Cleaner.AnyRunning(c.MustBeClosed))
            {
                lines.Add($"{c.Title}: пропущено — программа открыта");
                Log($"{c.Title}: пропущено, программа открыта");
                continue;
            }
            BusyText.Text = c.Id == "components"
                ? "Очистка компонентов Windows… это долго (5–15 минут), не выключай ПК."
                : $"{c.Title}…";
            Log($"--- {c.Title}");
            long got;
            try { got = await Task.Run(() => c.Clean(Log)); } catch (Exception ex) { Log(ex.Message); got = 0; }
            freed += got;
            lines.Add($"{c.Title}: {Fmt.Bytes(got)}");
        }

        var real = Math.Max(0, Cleaner.FreeSpace(sysRoot) - freeBefore);
        var shown = Math.Max(freed, real);
        Log($"Итого освобождено: {Fmt.Bytes(shown)}");
        OnFreed(shown);

        BusyTitle.Text = $"Освобождено {Fmt.Bytes(shown)}";
        BusyText.Text = string.Join("\n", lines);
        await Task.Delay(2500);
        Busy.Visibility = Visibility.Collapsed;

        LoadDrives();
        await MeasureCleanup();
        if (_result != null && _found != null) BuildFound();
        CleanTotal.Text = $"Готово! Освобождено {Fmt.Bytes(shown)}. " + CleanTotal.Text.Replace("Можно освободить", "Осталось");
    }

    private void OnJournal(object sender, RoutedEventArgs e)
    {
        if (File.Exists(Cleaner.LogPath)) Shell("notepad.exe", $"\"{Cleaner.LogPath}\"");
    }
}

// ================= Модели для списков =================

public sealed class DriveItem
{
    public string Root { get; init; } = "";
    public string Title { get; init; } = "";
    public string FreeText { get; init; } = "";
    public double BarWidth { get; init; }
    public Brush BarBrush { get; init; } = Brushes.Gray;
}

public sealed class RowItem
{
    public required Node Node { get; init; }
    public string Name { get; init; } = "";
    public string Icon { get; init; } = "";
    public string Hint { get; init; } = "";
    public Brush Dot { get; init; } = Brushes.Gray;
    public double BarWidth { get; init; }
    public string SizeText { get; init; } = "";
    public string PercentText { get; init; } = "";
}

public sealed class BigItem
{
    public required Node Node { get; init; }
    public string Name { get; init; } = "";
    public string Hint { get; init; } = "";
    public string DateText { get; init; } = "";
    public string SizeText { get; init; } = "";
    public Brush Dot { get; init; } = Brushes.Gray;
}

public sealed class KindItem
{
    public string Title { get; init; } = "";
    public Brush Brush { get; init; } = Brushes.Gray;
    public double BarWidth { get; init; }
    public string SizeText { get; init; } = "";
    public string PercentText { get; init; } = "";
}

public sealed class CatItem : INotifyPropertyChanged
{
    public required CleanCategory Category { get; init; }
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public Brush Dot { get; init; } = Brushes.Gray;
    public long Size { get; set; }

    private bool _checked;
    public bool Checked { get => _checked; set { _checked = value; Changed(); } }

    private bool _enabled = true;
    public bool Enabled { get => _enabled; set { _enabled = value; Changed(); } }

    private string _sizeText = "";
    public string SizeText { get => _sizeText; set { _sizeText = value; Changed(); } }

    private string _note = "";
    public string Note { get => _note; set { _note = value; Changed(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}
