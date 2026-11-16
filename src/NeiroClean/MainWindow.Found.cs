using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using NeiroClean.Core;
using NeiroClean.Ui;

namespace NeiroClean;

// Экран «Что мы нашли», карточка результата и здоровье батареи.
public partial class MainWindow
{
    private FoundData? _found;
    private long _freedSession;

    private async void OnFind(object sender, RoutedEventArgs e)
    {
        FindBtn.IsEnabled = false;
        FoundShareBtn.IsEnabled = false;
        FoundCards.Visibility = Visibility.Hidden;
        _result = null;
        var sys = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)) ?? @"C:\";
        FoundStatus.Text = $"Сканирую {sys.TrimEnd('\\')} … обычно это 10–60 секунд.";
        try
        {
            await Scan(sys);
            if (_result == null)
            {
                FoundStatus.Text = "Проверка остановлена. Нажми «Найти», чтобы начать заново.";
                return;
            }
            FoundStatus.Text = "Считаю, что из этого можно безопасно очистить…";
            await MeasureCleanup();
            BuildFound();
        }
        catch (Exception ex)
        {
            Cleaner.Log("Что мы нашли: " + ex.Message);
            FoundStatus.Text = "Не получилось проверить диск. Попробуй ещё раз.";
        }
        finally
        {
            FindBtn.IsEnabled = true;
        }
    }

    private static string TopLabelFor(Node n)
    {
        var a = FolderKnowledge.For(n.FullPath);
        if (a != null) return a.Title;
        return n.Name.ToLowerInvariant() switch
        {
            "users" => "Файлы пользователей",
            "windows" => "Windows",
            "program files" or "program files (x86)" => "Установленные программы",
            "programdata" => "Данные программ",
            "hiberfil.sys" => "Файл гибернации",
            "pagefile.sys" or "swapfile.sys" => "Файл подкачки",
            _ => n.IsDir ? "Другие папки" : "Другой файл",
        };
    }

    private static string FirstSentence(string s)
    {
        var i = s.IndexOf(". ", StringComparison.Ordinal);
        return i > 0 ? s.Substring(0, i + 1) : s;
    }

    private void BuildFound()
    {
        if (_result == null) return;
        var root = _result.Root;

        long total = 0, free = 0;
        try
        {
            var di = new DriveInfo(root.FullPath);
            total = di.TotalSize;
            free = di.AvailableFreeSpace;
        }
        catch { }
        if (total <= 0) total = Math.Max(1, root.Size);

        // 1. Главный потребитель
        var top = (root.Children ?? new List<Node>()).OrderByDescending(c => c.Size).FirstOrDefault();

        // 2. Проверенный кэш — только то, что входит в «чистку в один клик»
        var cache = _cats.Where(c => c.Category.Default && c.Size > 0).OrderByDescending(c => c.Size).ToList();
        var cacheSize = cache.Sum(c => c.Size);
        var cacheNames = string.Join(", ", cache.Take(3).Select(c => c.Title.ToLowerInvariant()));

        // 3. Ещё одна находка: то, что не входит в чистку в один клик, но занимает место
        string thirdTitle = "", thirdText = "";
        long thirdSize = 0;
        var extra = _cats.Where(c => !c.Category.Default && c.Size > 0).OrderByDescending(c => c.Size).FirstOrDefault();
        if (extra != null)
        {
            thirdTitle = extra.Title;
            thirdSize = extra.Size;
            thirdText = FirstSentence(extra.Description) + " Не входит в чистку в один клик — решай сам.";
        }
        else if (_result.BigFiles.Count > 0)
        {
            thirdTitle = $"Больших файлов (более 50 МБ): {_result.BigFiles.Count}";
            thirdSize = _result.BigFiles.Sum(b => b.Size);
            thirdText = "Посмотри их в разделе «Большие файлы»: часть может быть давно не нужна.";
        }

        _found = new FoundData
        {
            Disk = root.Name.TrimEnd('\\'),
            DiskFree = $"Свободно {Fmt.Bytes(free)} из {Fmt.Bytes(total)}",
            TopLabel = top != null ? TopLabelFor(top) : "—",
            TopName = top?.Name ?? "",
            TopSize = top?.Size ?? 0,
            TopPercent = top != null ? 100.0 * top.Size / total : 0,
            CacheSize = cacheSize,
            CacheNames = cacheNames.Length > 0 ? cacheNames : "",
            ThirdTitle = thirdTitle,
            ThirdSize = thirdSize,
            ThirdText = thirdText,
            Freed = _freedSession,
        };
        ShowFound();
    }

    private void ShowFound()
    {
        var d = _found;
        if (d == null) return;
        FoundTopTitle.Text = d.TopLabel;
        FoundTopSub.Text = d.TopName.Length > 0 ? $"{d.TopPercent:0.#}% диска · {d.TopName}" : "";
        FoundTopSize.Text = Fmt.Bytes(d.TopSize);

        FoundCacheTitle.Text = "Кэш и временные файлы";
        FoundCacheSub.Text = d.CacheSize > 0 ? d.CacheNames : "Проверенного кэша для очистки не нашлось.";
        FoundCacheSize.Text = d.CacheSize > 0 ? Fmt.Bytes(d.CacheSize) : "чисто";

        if (d.ThirdTitle.Length > 0)
        {
            FoundThirdTitle.Text = d.ThirdTitle;
            FoundThirdSub.Text = d.ThirdText;
            FoundThirdSize.Text = d.ThirdSize > 0 ? Fmt.Bytes(d.ThirdSize) : "";
        }
        else
        {
            FoundThirdTitle.Text = "Больше находок нет";
            FoundThirdSub.Text = "Ничего заметного, что стоило бы показать отдельно.";
            FoundThirdSize.Text = "";
        }

        FoundCards.Visibility = Visibility.Visible;
        FoundShareBtn.IsEnabled = true;
        FoundStatus.Text = $"Готово. Диск {d.Disk}: {d.DiskFree.ToLowerInvariant()}. Чистка — на вкладке «Чистка».";
        UpdateFreedText();
    }

    private void UpdateFreedText()
    {
        FoundFreed.Text = _freedSession > 0
            ? $"Освобождено в этой сессии: {Fmt.Bytes(_freedSession)}. Это считается отдельно от «можно очистить»: занятые файлы пропускаются."
            : "«Можно очистить» — это оценка. «Освобождено» считается отдельно, по свободному месту после чистки: занятые файлы пропускаются.";
    }

    /// <summary>Вызывается после чистки: запоминаем реально освобождённое.</summary>
    private void OnFreed(long freed)
    {
        _freedSession += freed;
        if (_found != null) _found.Freed = _freedSession;
        UpdateFreedText();
    }

    private void OnShareCard(object sender, RoutedEventArgs e)
    {
        if (_found == null) return;
        try
        {
            var bmp = ResultCard.Render(_found);
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Картинка PNG|*.png",
                FileName = "NeiroClean-результат.png",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            };
            if (dlg.ShowDialog(this) != true) return;
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(dlg.FileName)) enc.Save(fs);
            try { Clipboard.SetImage(bmp); } catch { }
            FoundStatus.Text = "Карточка сохранена и скопирована. На ней только цифры и названия категорий — без путей, имён и файлов.";
        }
        catch (Exception ex)
        {
            Cleaner.Log("Карточка: " + ex.Message);
            FoundStatus.Text = "Не получилось сохранить карточку.";
        }
    }

    // ================= Батарея =================

    private async void OnBattery(object sender, RoutedEventArgs e)
    {
        BatBtn.IsEnabled = false;
        BatStatus.Text = "Запрашиваю отчёт у Windows… это несколько секунд.";
        var b = await Task.Run(Battery.Read);
        BatBtn.IsEnabled = true;

        if (!b.Present)
        {
            BatPercent.Text = "—";
            BatVerdict.Text = "Батарея не найдена";
            BatDetails.Text = "Похоже, это стационарный компьютер или Windows не отдала данные о батарее. Для ноутбуков запусти проверку ещё раз.";
            BatStatus.Text = "Проверено " + b.CheckedAt.ToString("dd.MM.yyyy HH:mm");
            return;
        }
        if (!b.HasCapacity)
        {
            BatPercent.Text = "—";
            BatVerdict.Text = "Данных о ёмкости нет";
            BatDetails.Text = "Контроллер батареи не сообщил проектную или текущую ёмкость. Такое бывает у некоторых моделей.";
            BatStatus.Text = "Проверено " + b.CheckedAt.ToString("dd.MM.yyyy HH:mm");
            return;
        }

        var pct = b.Percent;
        BatPercent.Text = $"{pct:0}%";
        BatVerdict.Text = pct >= 80 ? "Батарея в хорошем состоянии"
            : pct >= 60 ? "Заметный износ"
            : "Сильный износ — заряд держится заметно меньше, чем у новой";
        BatDetails.Text =
            $"Проектная ёмкость (новая): {b.DesignMWh / 1000.0:0.0} Вт·ч\n" +
            $"Сейчас при полной зарядке: {b.FullMWh / 1000.0:0.0} Вт·ч\n" +
            (b.Cycles > 0 ? $"Циклов зарядки: {b.Cycles}\n" : "") +
            (b.Count > 1 ? $"Батарей: {b.Count} (цифры сложены)\n" : "") +
            "Пороги 80% и 60% — общий ориентир, а не гарантия.";
        BatStatus.Text = "Проверено " + b.CheckedAt.ToString("dd.MM.yyyy HH:mm");
        Cleaner.Log($"Батарея: {pct:0}% ({b.FullMWh}/{b.DesignMWh} мВт·ч)");
    }
}
