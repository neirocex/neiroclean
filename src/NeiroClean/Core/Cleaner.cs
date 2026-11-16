using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NeiroClean.Core;

/// <summary>Одна категория чистки: что это, насколько безопасно, сколько займёт и как чистить.</summary>
public sealed class CleanCategory
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required Level Level { get; init; }
    /// <summary>Входит в «Чистку в один клик».</summary>
    public bool Default { get; init; } = true;
    /// <summary>Посчитать, сколько освободится. -1 — заранее неизвестно.</summary>
    public required Func<long> Measure { get; init; }
    /// <summary>Почистить. Возвращает освобождённые байты.</summary>
    public required Func<Action<string>, long> Clean { get; init; }
    /// <summary>Программы, которые должны быть закрыты (иначе пропускаем).</summary>
    public string[] MustBeClosed { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Безопасная чистка. Принципы:
/// 1) удаляем только содержимое папок из белого списка — никогда сами системные папки;
/// 2) занятые файлы пропускаем; 3) временные файлы — только старше суток;
/// 4) всё пишется в журнал.
/// </summary>
public static class Cleaner
{
    private static string Env(string p) => Environment.ExpandEnvironmentVariables(p);
    private static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static readonly string LogPath = Path.Combine(Local, "NeiroClean", "journal.txt");

    public static void Log(string line)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
        }
        catch { }
    }

    // ---------- Белый список папок по категориям ----------

    private static IEnumerable<string> BrowserCaches()
    {
        var roots = new[]
        {
            Path.Combine(Local, @"Google\Chrome\User Data"),
            Path.Combine(Local, @"Microsoft\Edge\User Data"),
            Path.Combine(Local, @"Yandex\YandexBrowser\User Data"),
            Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data"),
            Path.Combine(Local, @"Opera Software\Opera Stable"),
        };
        var caches = new[] { "Cache", "Code Cache", "GPUCache", "ShaderCache", "GrShaderCache" };
        foreach (var root in roots.Where(Directory.Exists))
        {
            foreach (var c in caches) yield return Path.Combine(root, c);
            string[] profiles;
            try { profiles = Directory.GetDirectories(root); } catch { continue; }
            foreach (var p in profiles)
            {
                var name = Path.GetFileName(p);
                if (name != "Default" && !name.StartsWith("Profile ") && name != "Guest Profile") continue;
                foreach (var c in caches) yield return Path.Combine(p, c);
                yield return Path.Combine(p, @"Service Worker\CacheStorage");
            }
        }
        var ff = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
        if (Directory.Exists(ff))
        {
            string[] profiles;
            try { profiles = Directory.GetDirectories(ff); } catch { profiles = Array.Empty<string>(); }
            foreach (var p in profiles) yield return Path.Combine(p, "cache2");
        }
    }

    private static string[] TempDirs => new[] { Path.GetTempPath(), Path.Combine(Win, "Temp") };

    private static string[] CrashDirs => new[]
    {
        Path.Combine(Local, "CrashDumps"),
        Path.Combine(Win, "Minidump"),
        Env(@"%ProgramData%\Microsoft\Windows\WER\ReportArchive"),
        Env(@"%ProgramData%\Microsoft\Windows\WER\ReportQueue"),
        Path.Combine(Local, @"Microsoft\Windows\WER\ReportArchive"),
        Path.Combine(Local, @"Microsoft\Windows\WER\ReportQueue"),
    };

    private static string[] ShaderDirs => new[]
    {
        Path.Combine(Local, "D3DSCache"),
        Path.Combine(Local, @"NVIDIA\DXCache"),
        Path.Combine(Local, @"NVIDIA\GLCache"),
        Path.Combine(Local, @"AMD\DxCache"),
        Path.Combine(Local, @"AMD\DxcCache"),
        Path.Combine(Local, @"AMD\GLCache"),
    };

    private static string[] MessengerCaches => new[]
    {
        Path.Combine(Roaming, @"Telegram Desktop\tdata\user_data"),
        Path.Combine(Roaming, @"discord\Cache"),
        Path.Combine(Roaming, @"discord\Code Cache"),
        Path.Combine(Roaming, @"discord\GPUCache"),
    };

    public static List<CleanCategory> Categories()
    {
        var thumbDir = Path.Combine(Local, @"Microsoft\Windows\Explorer");
        var memoryDmp = Path.Combine(Win, "MEMORY.DMP");
        var hiber = Path.Combine(Path.GetPathRoot(Win) ?? @"C:\", "hiberfil.sys");

        return new List<CleanCategory>
        {
            new()
            {
                Id = "temp", Title = "Временные файлы",
                Description = "Мусор, который программы и Windows забыли убрать. Удаляются только файлы старше суток, занятые пропускаются.",
                Level = Level.Safe,
                Measure = () => TempDirs.Sum(d => DirSize(d, olderThanHours: 24)),
                Clean = log => TempDirs.Sum(d => CleanDir(d, log, olderThanHours: 24)),
            },
            new()
            {
                Id = "wu", Title = "Кэш обновлений Windows",
                Description = "Скачанные установщики уже установленных обновлений. Часто занимают несколько гигабайт.",
                Level = Level.Safe,
                Measure = () => DirSize(Path.Combine(Win, @"SoftwareDistribution\Download")),
                Clean = log =>
                {
                    // Останавливаем службы обновлений, чтобы не оборвать загрузку на середине, потом запускаем обратно
                    RunProcess("net.exe", "stop wuauserv /y", log, timeoutMinutes: 2);
                    RunProcess("net.exe", "stop bits /y", log, timeoutMinutes: 2);
                    try
                    {
                        return CleanDir(Path.Combine(Win, @"SoftwareDistribution\Download"), log);
                    }
                    finally
                    {
                        RunProcess("net.exe", "start bits", log, timeoutMinutes: 2);
                        RunProcess("net.exe", "start wuauserv", log, timeoutMinutes: 2);
                    }
                },
            },
            new()
            {
                Id = "browsers", Title = "Кэш браузеров",
                Description = "Chrome, Edge, Яндекс, Opera, Brave, Firefox. Только кэш — пароли, история и закладки не трогаются. Открытые браузеры пропускаются.",
                Level = Level.Safe,
                MustBeClosed = new[] { "chrome", "msedge", "browser", "opera", "brave", "firefox" },
                Measure = () => BrowserCaches().Sum(d => DirSize(d)),
                Clean = log => BrowserCaches().Sum(d => CleanDir(d, log)),
            },
            new()
            {
                Id = "messengers", Title = "Кэш мессенджеров",
                Description = "Картинки и видео из чатов Telegram Desktop и кэш Discord. При открытии чата скачаются заново. Открытые программы пропускаются.",
                Level = Level.Safe,
                MustBeClosed = new[] { "telegram", "discord" },
                Measure = () => MessengerCaches.Sum(d => DirSize(d)),
                Clean = log => MessengerCaches.Sum(d => CleanDir(d, log)),
            },
            new()
            {
                Id = "thumbs", Title = "Кэш миниатюр",
                Description = "Превью картинок в проводнике. Пересоздадутся сами. Занятые проводником файлы пропускаются.",
                Level = Level.Safe,
                Measure = () => FilesSize(thumbDir, "thumbcache_*.db") + FilesSize(thumbDir, "iconcache_*.db"),
                Clean = log => CleanFiles(thumbDir, "thumbcache_*.db", log) + CleanFiles(thumbDir, "iconcache_*.db", log),
            },
            new()
            {
                Id = "crash", Title = "Отчёты и дампы ошибок",
                Description = "Отчёты о падениях программ и дампы синих экранов. Нужны только для разбора сбоев.",
                Level = Level.Safe,
                Measure = () => CrashDirs.Sum(d => DirSize(d)) + FileSize(memoryDmp),
                Clean = log => CrashDirs.Sum(d => CleanDir(d, log)) + DeleteFile(memoryDmp, log),
            },
            new()
            {
                Id = "shaders", Title = "Кэш шейдеров видеокарты",
                Description = "NVIDIA, AMD, DirectX. Этот кэш нужен, чтобы игры быстрее загружались и меньше нагружали процессор. После очистки он наполнится заново, но игры могут дольше загружаться и подтормаживать. Чисти осознанно, например при проблемах с графикой.",
                Level = Level.Safe,
                Default = false,
                Measure = () => ShaderDirs.Sum(d => DirSize(d)),
                Clean = log => ShaderDirs.Sum(d => CleanDir(d, log)),
            },
            new()
            {
                Id = "delivery", Title = "Кэш оптимизации доставки",
                Description = "Куски обновлений, которыми Windows делится с другими ПК. Чистится официальной командой Windows.",
                Level = Level.Safe,
                Measure = () => DirSize(Path.Combine(Win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache")),
                Clean = log =>
                {
                    var dir = Path.Combine(Win, @"ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache");
                    var before = DirSize(dir);
                    RunPowerShell("Delete-DeliveryOptimizationCache -Force", log);
                    return Math.Max(0, before - DirSize(dir));
                },
            },
            new()
            {
                Id = "recycle", Title = "Корзина",
                Description = "Файлы, которые ты уже удалил. После очистки их не вернуть — загляни в корзину, если сомневаешься.",
                Level = Level.Safe,
                Default = false,
                Measure = RecycleBinSize,
                Clean = log =>
                {
                    var before = RecycleBinSize();
                    var r = SHEmptyRecycleBin(IntPtr.Zero, null, SherbNoConfirmation | SherbNoProgressUi | SherbNoSound);
                    log($"Корзина очищена (код {r})");
                    return before;
                },
            },
            new()
            {
                Id = "components", Title = "Очистка компонентов Windows",
                Description = "Официальная очистка старых версий системных файлов (DISM). Безопасна, но идёт 5–15 минут. Размер заранее неизвестен — обычно от сотен МБ до нескольких ГБ.",
                Level = Level.Careful,
                Default = false,
                Measure = () => -1,
                Clean = log =>
                {
                    var before = FreeSpace(Win);
                    RunProcess("dism.exe", "/online /cleanup-image /startcomponentcleanup", log, timeoutMinutes: 40);
                    return Math.Max(0, FreeSpace(Win) - before);
                },
            },
            new()
            {
                Id = "hiber", Title = "Файл гибернации",
                Description = "Размером с оперативную память. Отключится гибернация и «быстрый запуск» — ноутбук будет только засыпать. Вернуть: powercfg /h on.",
                Level = Level.Careful,
                Default = false,
                Measure = () => FileSize(hiber),
                Clean = log =>
                {
                    var before = FileSize(hiber);
                    RunProcess("powercfg.exe", "/hibernate off", log, timeoutMinutes: 2);
                    return File.Exists(hiber) ? 0 : before;
                },
            },
        };
    }

    // ---------- Точка восстановления ----------

    /// <summary>
    /// Создаёт точку восстановления и проверяет, что она действительно появилась.
    /// Windows по умолчанию не создаёт новую точку, если с прошлой прошло меньше суток, и при этом не выдаёт ошибку.
    /// Возвращает: 1 — создана, 0 — не создана (Windows пропустила или отключена защита), -1 — ошибка.
    /// </summary>
    public static int CreateRestorePoint(Action<string> log)
    {
        var code = RunPowerShell(
            "Enable-ComputerRestore -Drive \"$env:SystemDrive\\\" -ErrorAction SilentlyContinue; " +
            "$a = (Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Sort-Object SequenceNumber | Select-Object -Last 1).SequenceNumber; " +
            "Checkpoint-Computer -Description 'NeiroClean' -RestorePointType 'MODIFY_SETTINGS' -ErrorAction Stop; " +
            "$b = (Get-ComputerRestorePoint -ErrorAction SilentlyContinue | Sort-Object SequenceNumber | Select-Object -Last 1).SequenceNumber; " +
            "if ($b -ne $null -and $b -ne $a) { exit 0 } else { exit 3 }",
            log);
        return code == 0 ? 1 : code == 3 ? 0 : -1;
    }

    // ---------- Служебное ----------

    public static bool AnyRunning(string[] processNames) =>
        processNames.Any(n =>
        {
            try { return Process.GetProcessesByName(n).Length > 0; } catch { return false; }
        });

    public static long FreeSpace(string anyPath)
    {
        try { return new DriveInfo(Path.GetPathRoot(anyPath)!).AvailableFreeSpace; } catch { return 0; }
    }

    private static readonly EnumerationOptions All = new()
    {
        IgnoreInaccessible = true,
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
    };

    public static long DirSize(string dir, int olderThanHours = 0)
    {
        if (!Directory.Exists(dir)) return 0;
        var limit = DateTime.Now.AddHours(-olderThanHours);
        long sum = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", All))
            {
                try
                {
                    if (olderThanHours > 0 && f.LastWriteTime > limit) continue;
                    sum += f.Length;
                }
                catch { }
            }
        }
        catch { }
        return sum;
    }

    /// <summary>Удаляет содержимое папки (саму папку оставляет). Занятые файлы пропускает.</summary>
    public static long CleanDir(string dir, Action<string> log, int olderThanHours = 0)
    {
        if (!Directory.Exists(dir) || !IsWhitelisted(dir)) return 0;
        var limit = DateTime.Now.AddHours(-olderThanHours);
        long freed = 0;
        int deleted = 0, skipped = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", All))
            {
                try
                {
                    if (olderThanHours > 0 && f.LastWriteTime > limit) continue;
                    var len = f.Length;
                    if (f.IsReadOnly) f.IsReadOnly = false;
                    f.Delete();
                    freed += len;
                    deleted++;
                }
                catch { skipped++; }
            }
            // Пустые подпапки (саму папку не трогаем)
            foreach (var d in new DirectoryInfo(dir).EnumerateDirectories("*", All).OrderByDescending(x => x.FullName.Length))
            {
                try
                {
                    if (!d.EnumerateFileSystemInfos().Any()) d.Delete();
                }
                catch { }
            }
        }
        catch { }
        if (deleted > 0 || skipped > 0) log($"{dir}: удалено {deleted} ({Fmt.Bytes(freed)}), пропущено занятых {skipped}");
        return freed;
    }

    private static long FilesSize(string dir, string mask)
    {
        if (!Directory.Exists(dir)) return 0;
        try { return new DirectoryInfo(dir).EnumerateFiles(mask).Sum(f => f.Length); } catch { return 0; }
    }

    private static long CleanFiles(string dir, string mask, Action<string> log)
    {
        if (!Directory.Exists(dir) || !IsWhitelisted(dir)) return 0;
        long freed = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles(mask))
            {
                try
                {
                    var len = f.Length;
                    f.Delete();
                    freed += len;
                }
                catch { }
            }
        }
        catch { }
        if (freed > 0) log($"{dir}\\{mask}: {Fmt.Bytes(freed)}");
        return freed;
    }

    private static long FileSize(string path)
    {
        try { return File.Exists(path) ? new FileInfo(path).Length : 0; } catch { return 0; }
    }

    private static long DeleteFile(string path, Action<string> log)
    {
        try
        {
            if (!File.Exists(path)) return 0;
            var len = new FileInfo(path).Length;
            File.Delete(path);
            log($"Удалён {path} ({Fmt.Bytes(len)})");
            return len;
        }
        catch { return 0; }
    }

    /// <summary>Последний рубеж: чистить можно только внутри известных безопасных мест.</summary>
    private static bool IsWhitelisted(string dir)
    {
        var full = Path.GetFullPath(dir).TrimEnd('\\').ToLowerInvariant();
        var win = Win.ToLowerInvariant();
        string[] forbidden =
        {
            win, win + @"\system32", win + @"\winsxs", win + @"\syswow64",
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles).ToLowerInvariant(),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86).ToLowerInvariant(),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).ToLowerInvariant(),
            Local.ToLowerInvariant(), Roaming.ToLowerInvariant(),
            (Path.GetPathRoot(Win) ?? @"c:\").TrimEnd('\\').ToLowerInvariant(),
        };
        if (forbidden.Contains(full)) return false;
        var advice = FolderKnowledge.For(full);
        return advice?.Level == Level.Safe;
    }

    private static int RunPowerShell(string command, Action<string> log) =>
        RunProcess("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{command.Replace("\"", "\\\"")}\"", log, timeoutMinutes: 5);

    private static int RunProcess(string file, string args, Action<string> log, int timeoutMinutes)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            p.OutputDataReceived += (_, _) => { };
            p.ErrorDataReceived += (_, _) => { };
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (!p.WaitForExit(timeoutMinutes * 60_000))
            {
                try { p.Kill(true); } catch { }
                log($"{file} {args}: прервано по времени");
                return -1;
            }
            log($"{file} {args}: код {p.ExitCode}");
            return p.ExitCode;
        }
        catch (Exception e)
        {
            log($"{file}: {e.Message}");
            return -1;
        }
    }

    // ---------- Корзина (Windows API) ----------

    // В 64-битной Windows структура выровнена по 8 байт (24 байта). С Pack=4 Windows отвечала ошибкой и корзина казалась пустой.
    [StructLayout(LayoutKind.Sequential)]
    private struct ShQueryRbInfo
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref ShQueryRbInfo pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    private const uint SherbNoConfirmation = 0x1, SherbNoProgressUi = 0x2, SherbNoSound = 0x4;

    public static long RecycleBinSize()
    {
        try
        {
            var info = new ShQueryRbInfo { cbSize = Marshal.SizeOf<ShQueryRbInfo>() };
            if (SHQueryRecycleBin(null, ref info) == 0 && info.i64Size > 0) return info.i64Size;
        }
        catch { }
        // Запасной способ: считаем папки $Recycle.Bin на всех дисках
        long sum = 0;
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.IsReady && d.DriveType == DriveType.Fixed) sum += DirSize(Path.Combine(d.RootDirectory.FullName, "$Recycle.Bin"));
            }
            catch { }
        }
        return sum;
    }

    // ---------- Удаление выбранного пользователем — в корзину ----------

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct op);

    private const uint FoDelete = 0x3;
    private const ushort FofAllowUndo = 0x40, FofNoConfirmation = 0x10, FofSilent = 0x4, FofNoErrorUi = 0x400, FofWantNukeWarning = 0x4000;

    /// <summary>Отправить файл или папку в корзину (можно вернуть).</summary>
    public static bool SendToRecycleBin(string path)
    {
        var op = new ShFileOpStruct
        {
            wFunc = FoDelete,
            pFrom = path + "\0\0",
            fFlags = (ushort)(FofAllowUndo | FofNoConfirmation | FofWantNukeWarning),
        };
        var r = SHFileOperation(ref op);
        Log($"В корзину: {path} (код {r})");
        return r == 0 && op.fAnyOperationsAborted == 0;
    }
}
