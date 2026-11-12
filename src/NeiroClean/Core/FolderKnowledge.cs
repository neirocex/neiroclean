using System.IO;
namespace NeiroClean.Core;

public enum Level { Unknown, Safe, Careful, Danger }

/// <summary>Совет по папке: что это простым языком и можно ли удалять.</summary>
public sealed record Advice(Level Level, string Title, string Text);

/// <summary>
/// «Светофор»: база знаний о папках Windows и популярных программ.
/// Правило применяется к папке и всему, что внутри; побеждает самое точное (длинное) правило.
/// В шаблонах: %ПЕРЕМЕННАЯ% раскрывается, «*» — любое одно имя папки.
/// </summary>
public static class FolderKnowledge
{
    private sealed record Rule(string[] Segments, Advice Advice);

    private static readonly List<Rule> Rules = new();

    private static void R(string pattern, Level level, string title, string text)
    {
        var expanded = Environment.ExpandEnvironmentVariables(pattern);
        if (expanded.Contains('%')) return; // переменной нет на этом ПК
        var segs = Split(expanded);
        Rules.Add(new Rule(segs, new Advice(level, title, text)));
    }

    private static string[] Split(string path) =>
        path.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant().Split('\\', StringSplitOptions.RemoveEmptyEntries);

    static FolderKnowledge()
    {
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var sys = Path.GetPathRoot(win) ?? @"C:\";

        // ---------- Не трогать ----------
        R(win, Level.Danger, "Windows", "Сама система. Удаление файлов отсюда вручную может сделать Windows незагружаемой. Чистить только через «Чистку» в NeiroClean.");
        R(@"%ProgramFiles%", Level.Danger, "Установленные программы", "Программы удаляют через «Параметры → Приложения», а не удалением папок — иначе останутся сломанные записи.");
        R(@"%ProgramFiles(x86)%", Level.Danger, "Установленные программы (32-бит)", "Программы удаляют через «Параметры → Приложения», а не удалением папок.");
        R(@"%ProgramData%", Level.Danger, "Общие данные программ", "Настройки и базы программ для всех пользователей. Вручную не удалять.");
        R(sys + "System Volume Information", Level.Danger, "Точки восстановления", "Здесь живут точки восстановления Windows. Место освобождается через «Защита системы → Настроить».");
        R(sys + "pagefile.sys", Level.Danger, "Файл подкачки", "Нужен Windows как запасная память. Размер настраивается в параметрах системы, удалять нельзя.");
        R(sys + "swapfile.sys", Level.Danger, "Файл подкачки приложений", "Служебный файл Windows, удалять нельзя.");
        R(sys + "Recovery", Level.Danger, "Среда восстановления", "Нужна, чтобы починить Windows, если она не загрузится.");
        R(sys + "Boot", Level.Danger, "Загрузчик", "Файлы загрузки Windows.");
        R(@"%USERPROFILE%\Documents", Level.Danger, "Документы", "Твои личные файлы. NeiroClean их не трогает — смотри и решай сам.");
        R(@"%USERPROFILE%\Desktop", Level.Danger, "Рабочий стол", "Твои личные файлы.");
        R(@"%USERPROFILE%\Pictures", Level.Danger, "Изображения", "Твои фото. Перед удалением лучше сохранить копию в облако или на флешку.");
        R(@"%USERPROFILE%\Videos", Level.Careful, "Видео", "Твои видео — частый «пожиратель» места. Проверь, что можно удалить или перенести.");
        R(@"%USERPROFILE%\Music", Level.Careful, "Музыка", "Твоя музыка.");
        R(@"%APPDATA%", Level.Careful, "Настройки программ (Roaming)", "Профили и настройки программ. Удалять целиком нельзя, но внутри бывают большие кэши — смотри подсказки по папкам.");
        R(@"%LOCALAPPDATA%", Level.Careful, "Данные программ (Local)", "Кэши и данные программ. Внутри много безопасного мусора — NeiroClean подсветит его зелёным.");

        // ---------- Осторожно ----------
        R(@"%USERPROFILE%\Downloads", Level.Careful, "Загрузки", "Всё, что скачано из интернета: установщики, архивы, видео. Обычно тут много старого — проверь и удали ненужное.");
        R(sys + "Windows.old", Level.Careful, "Старая версия Windows", "Остаётся после большого обновления, нужна для отката. Если всё работает больше 10 дней — можно удалить через «Параметры → Система → Память → Временные файлы → Предыдущие установки Windows».");
        R(sys + "hiberfil.sys", Level.Careful, "Файл гибернации", "Размером с оперативную память. Можно убрать в «Чистке», но тогда отключатся гибернация и быстрый запуск.");
        R(sys + "$Recycle.Bin", Level.Safe, "Корзина", "Удалённые файлы. Очищается кнопкой в «Чистке».");
        R(win + @"\WinSxS", Level.Danger, "Хранилище компонентов", "Самая «страшная» папка Windows. Вручную трогать нельзя! Безопасно уменьшается только официальной очисткой компонентов в «Чистке».");
        R(win + @"\Installer", Level.Danger, "Установщики программ", "Нужны для удаления и обновления программ. Не трогать.");
        R(win + @"\System32", Level.Danger, "Ядро Windows", "Не трогать ни при каких условиях.");
        R(@"%USERPROFILE%\.gradle", Level.Careful, "Кэш Gradle", "Кэш сборки Android-проектов. Можно удалить, скачается заново при следующей сборке.");
        R(@"%USERPROFILE%\.nuget", Level.Careful, "Кэш NuGet", "Пакеты для разработки на .NET. Скачаются заново при необходимости.");
        R(@"%USERPROFILE%\.android", Level.Careful, "Эмуляторы Android", "Образы эмуляторов Android Studio — бывают по 10+ ГБ. Удаляй ненужные через Android Studio.");
        R(@"%LOCALAPPDATA%\Docker", Level.Careful, "Docker", "Образы и контейнеры Docker. Чистить командой docker system prune.");
        R(@"%APPDATA%\Apple Computer\MobileSync\Backup", Level.Careful, "Резервные копии iPhone", "Бэкапы iPhone из iTunes. Старые можно удалить в iTunes → Настройки → Устройства.");
        R(@"%LOCALAPPDATA%\Packages", Level.Careful, "Данные приложений из Microsoft Store", "Внутри бывают большие кэши, но удалять вслепую нельзя.");

        // ---------- Безопасно ----------
        R(@"%TEMP%", Level.Safe, "Временные файлы", "Мусор, который программы забыли за собой убрать. Безопасно чистится в «Чистке».");
        R(win + @"\Temp", Level.Safe, "Временные файлы Windows", "Безопасно чистится в «Чистке».");
        R(win + @"\SoftwareDistribution\Download", Level.Safe, "Кэш обновлений Windows", "Скачанные установщики обновлений. После установки они не нужны — безопасно чистится в «Чистке».");
        R(win + @"\Logs", Level.Careful, "Журналы Windows", "Логи системы. Обычно немного места, чистить не обязательно.");
        R(win + @"\Minidump", Level.Safe, "Дампы ошибок (синие экраны)", "Нужны только для разбора причин синего экрана. Можно удалить.");
        R(win + @"\MEMORY.DMP", Level.Safe, "Полный дамп памяти", "Создаётся при синем экране, бывает размером с оперативку. Можно удалить.");
        R(@"%ProgramData%\Microsoft\Windows\WER", Level.Safe, "Отчёты об ошибках", "Отчёты для Microsoft о сбоях программ. Можно удалить.");
        R(@"%LOCALAPPDATA%\CrashDumps", Level.Safe, "Дампы падений программ", "Можно удалить.");
        R(@"%LOCALAPPDATA%\Microsoft\Windows\INetCache", Level.Safe, "Кэш интернета Windows", "Можно удалить.");
        R(@"%LOCALAPPDATA%\Microsoft\Windows\Explorer", Level.Safe, "Кэш миниатюр", "Картинки-превью в проводнике. Пересоздадутся сами.");
        R(@"%LOCALAPPDATA%\D3DSCache", Level.Safe, "Кэш шейдеров DirectX", "Пересоздастся сам. Первый запуск игр может быть чуть дольше.");
        R(@"%LOCALAPPDATA%\NVIDIA\DXCache", Level.Safe, "Кэш шейдеров NVIDIA", "Пересоздастся сам.");
        R(@"%LOCALAPPDATA%\NVIDIA\GLCache", Level.Safe, "Кэш шейдеров NVIDIA (OpenGL)", "Пересоздастся сам.");
        R(@"%LOCALAPPDATA%\AMD\DxCache", Level.Safe, "Кэш шейдеров AMD", "Пересоздастся сам.");
        R(@"%LOCALAPPDATA%\AMD\DxcCache", Level.Safe, "Кэш шейдеров AMD", "Пересоздастся сам.");

        // Браузеры: только кэш, профили и пароли не трогаем
        foreach (var (browser, root) in new[]
                 {
                     ("Google Chrome", @"%LOCALAPPDATA%\Google\Chrome\User Data"),
                     ("Microsoft Edge", @"%LOCALAPPDATA%\Microsoft\Edge\User Data"),
                     ("Яндекс Браузер", @"%LOCALAPPDATA%\Yandex\YandexBrowser\User Data"),
                     ("Brave", @"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data"),
                     ("Opera", @"%LOCALAPPDATA%\Opera Software\Opera Stable"),
                 })
        {
            R(root, Level.Danger, $"Профиль {browser}", "Закладки, пароли, история и расширения. Удалять нельзя — потеряешь всё это. Безопасен только кэш внутри.");
            foreach (var cache in new[] { "Cache", "Code Cache", "GPUCache", "Service Worker\\CacheStorage", "ShaderCache", "GrShaderCache" })
            {
                R(root + @"\*\" + cache, Level.Safe, $"Кэш {browser}", "Сохранённые куски сайтов. Безопасно: сайты просто скачаются заново. Чистится в «Чистке».");
                R(root + @"\" + cache, Level.Safe, $"Кэш {browser}", "Сохранённые куски сайтов. Безопасно чистится в «Чистке».");
            }
        }
        R(@"%APPDATA%\Mozilla\Firefox\Profiles", Level.Danger, "Профиль Firefox", "Закладки, пароли и история. Удалять нельзя.");
        R(@"%LOCALAPPDATA%\Mozilla\Firefox\Profiles\*\cache2", Level.Safe, "Кэш Firefox", "Безопасно чистится в «Чистке».");

        // Мессенджеры и программы
        R(@"%APPDATA%\Telegram Desktop\tdata", Level.Danger, "Данные Telegram", "Вход в аккаунт и настройки. Целиком удалять нельзя — придётся входить заново.");
        R(@"%APPDATA%\Telegram Desktop\tdata\user_data", Level.Safe, "Кэш Telegram", "Картинки, видео и стикеры из чатов. Безопасно: при открытии чата скачаются заново. Чистится в «Чистке».");
        R(@"%USERPROFILE%\Downloads\Telegram Desktop", Level.Careful, "Файлы, скачанные из Telegram", "То, что ты сохранял из чатов. Проверь перед удалением.");
        R(@"%APPDATA%\discord\Cache", Level.Safe, "Кэш Discord", "Безопасно чистится в «Чистке».");
        R(@"%APPDATA%\discord\Code Cache", Level.Safe, "Кэш Discord", "Безопасно чистится в «Чистке».");
        R(win + @"\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache", Level.Safe, "Кэш оптимизации доставки", "Куски обновлений Windows. Безопасно чистится в «Чистке» официальной командой Windows.");
        R(sys + "$WINDOWS.~BT", Level.Careful, "Остатки обновления Windows", "Временные файлы большого обновления Windows. Удаляются через «Параметры → Система → Память → Временные файлы».");
        R(sys + "$Windows.~WS", Level.Careful, "Остатки обновления Windows", "Удаляются через «Параметры → Система → Память → Временные файлы».");
        R(sys + "DumpStack.log", Level.Safe, "Журнал аварийного дампа", "Маленький служебный файл, место не занимает.");
        R(@"%APPDATA%\discord\GPUCache", Level.Safe, "Кэш Discord", "Безопасно чистится в «Чистке».");
        R(@"%LOCALAPPDATA%\AMD\GLCache", Level.Safe, "Кэш шейдеров AMD (OpenGL)", "Пересоздастся сам.");
        R(@"%LOCALAPPDATA%\Microsoft\Windows\WER", Level.Safe, "Отчёты об ошибках", "Отчёты о сбоях программ. Можно удалить.");
        R(@"%APPDATA%\Zoom",Level.Careful, "Zoom", "Настройки и записи Zoom.");
        R(@"%LOCALAPPDATA%\npm-cache", Level.Safe, "Кэш npm", "Пакеты для разработки на JavaScript. Скачаются заново.");
        R(@"%LOCALAPPDATA%\pip\cache", Level.Safe, "Кэш pip", "Пакеты Python. Скачаются заново.");
        R(@"%LOCALAPPDATA%\Steam\htmlcache", Level.Safe, "Кэш Steam", "Кэш страниц магазина Steam.");
        R(@"%ProgramFiles(x86)%\Steam\steamapps\common", Level.Careful, "Игры Steam", "Установленные игры. Удаляй через Steam, а не папкой.");
        R(@"%ProgramFiles(x86)%\Steam\steamapps\shadercache", Level.Safe, "Кэш шейдеров Steam", "Пересоздастся сам.");
        R(@"%ProgramFiles(x86)%\Steam\steamapps\downloading", Level.Careful, "Незаконченные загрузки Steam", "Если загрузка не идёт — можно удалить.");
    }

    /// <summary>Совет для пути (или null, если про эту папку ничего не известно).</summary>
    public static Advice? For(string fullPath)
    {
        var segs = Split(fullPath);
        Rule? best = null;
        foreach (var r in Rules)
        {
            if (r.Segments.Length > segs.Length) continue;
            var ok = true;
            for (int i = 0; i < r.Segments.Length; i++)
            {
                if (r.Segments[i] != "*" && r.Segments[i] != segs[i]) { ok = false; break; }
            }
            if (ok && (best == null || r.Segments.Length > best.Segments.Length)) best = r;
        }
        return best?.Advice;
    }
}
