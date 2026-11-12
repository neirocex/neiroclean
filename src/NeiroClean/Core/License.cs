using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace NeiroClean.Core;

/// <summary>Активация через Telegram-бота. Ключ подписан сервером и привязан к компьютеру.</summary>
public sealed class LicenseInfo
{
    public long UserId { get; init; }
    public string Device { get; init; } = "";
    public string Tier { get; init; } = "free";
    public string Name { get; init; } = "";
    public DateTimeOffset IssuedAt { get; init; }
    public DateTimeOffset Expires { get; init; }
    public bool IsPro => Tier == "pro";
}

public static class License
{
    public const string Server = "http://83.220.172.238:8787";
    public const string BotUrl = "https://t.me/vrekki_bot?start=neiroclean";

    // Публичный ключ сервера (секретный остаётся только на сервере)
    private const string PublicKeyPem = @"-----BEGIN PUBLIC KEY-----
MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE0cWgExjYyFG76QsSCB+tIfqrzy1b
CDMYuOnSzasYI8qiHzUGsVa9EoPjAEIrnZk7dhX3a5+JDE3NLNl657IOwQ==
-----END PUBLIC KEY-----";

    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NeiroClean", "license.dat");

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    public static LicenseInfo? Current { get; private set; }
    public static string LatestVersion { get; private set; } = "";

    public static Version AppVersion =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);

    public static bool UpdateAvailable =>
        Version.TryParse(LatestVersion, out var v) && v > new Version(AppVersion.Major, AppVersion.Minor, Math.Max(0, AppVersion.Build));

    private static string? _device;

    /// <summary>Отпечаток компьютера: хэш от MachineGuid Windows. Сам номер никуда не отправляется.</summary>
    public static string DeviceId
    {
        get
        {
            if (_device != null) return _device;
            string raw;
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                raw = k?.GetValue("MachineGuid") as string ?? Environment.MachineName;
            }
            catch
            {
                raw = Environment.MachineName;
            }
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes("neiroclean|" + raw.Trim().ToLowerInvariant()));
            return _device = Convert.ToHexString(hash)[..32].ToLowerInvariant();
        }
    }

    // ---------- Загрузка и проверка ключа ----------

    public static void Load()
    {
        try
        {
            if (File.Exists(StorePath)) Current = Verify(File.ReadAllText(StorePath).Trim());
        }
        catch
        {
            Current = null;
        }
    }

    private static void Save(string token)
    {
        var info = Verify(token);
        if (info == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, token);
        Current = info;
    }

    public static void Forget()
    {
        try { File.Delete(StorePath); } catch { }
        Current = null;
    }

    private static LicenseInfo? Verify(string token)
    {
        if (PublicKeyPem.StartsWith("__")) return null;
        var parts = token.Split('.');
        if (parts.Length != 2) return null;
        var payload = B64(parts[0]);
        var sig = B64(parts[1]);
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(PublicKeyPem);
        if (!ecdsa.VerifyData(payload, sig, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence)) return null;

        using var doc = JsonDocument.Parse(payload);
        var r = doc.RootElement;
        var info = new LicenseInfo
        {
            UserId = r.GetProperty("u").GetInt64(),
            Device = r.GetProperty("d").GetString() ?? "",
            Tier = r.GetProperty("t").GetString() ?? "free",
            Name = r.TryGetProperty("n", out var n) ? n.GetString() ?? "" : "",
            IssuedAt = DateTimeOffset.FromUnixTimeSeconds(r.GetProperty("iat").GetInt64()),
            Expires = DateTimeOffset.FromUnixTimeSeconds(r.GetProperty("exp").GetInt64()),
        };
        if (info.Device != DeviceId) return null;               // ключ с другого компьютера
        if (info.Expires < DateTimeOffset.UtcNow) return null;  // давно не было связи
        return info;
    }

    private static byte[] B64(string s)
    {
        s = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s + new string('=', (4 - s.Length % 4) % 4));
    }

    // ---------- Активация ----------

    public sealed record Start(string Code, string Url);

    public static async Task<Start?> BeginAsync()
    {
        var resp = await Http.PostAsJsonAsync(Server + "/nc/start", new
        {
            device = DeviceId,
            name = Environment.MachineName,
            ver = AppVersion.ToString(3),
        });
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var r = doc.RootElement;
        if (r.GetProperty("status").GetString() != "ok") return null;
        return new Start(r.GetProperty("code").GetString()!, r.GetProperty("url").GetString()!);
    }

    /// <summary>Ждём, пока человек подтвердит вход в боте. true — активировано.</summary>
    public static async Task<bool> WaitAsync(string code, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var json = await Http.GetStringAsync($"{Server}/nc/poll?code={Uri.EscapeDataString(code)}", ct);
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                var status = r.GetProperty("status").GetString();
                if (status == "ok")
                {
                    Save(r.GetProperty("token").GetString()!);
                    LatestVersion = r.TryGetProperty("latest", out var l) ? l.GetString() ?? "" : "";
                    return Current != null;
                }
                if (status == "expired") return false;
            }
            catch (OperationCanceledException) { return false; }
            catch { /* нет сети — пробуем ещё */ }
            try { await Task.Delay(2000, ct); } catch { return false; }
        }
        return false;
    }

    public enum RefreshResult { Ok, Offline, NoSubscription, Revoked }

    /// <summary>Продлить ключ (раз в сутки). Отписался — ключ удаляется.</summary>
    public static async Task<RefreshResult> RefreshAsync()
    {
        if (!File.Exists(StorePath)) return RefreshResult.Revoked;
        try
        {
            var token = File.ReadAllText(StorePath).Trim();
            var resp = await Http.PostAsJsonAsync(Server + "/nc/refresh", new { token });
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var r = doc.RootElement;
            LatestVersion = r.TryGetProperty("latest", out var l) ? l.GetString() ?? "" : LatestVersion;
            switch (r.GetProperty("status").GetString())
            {
                case "ok":
                    Save(r.GetProperty("token").GetString()!);
                    return RefreshResult.Ok;
                case "denied":
                    var reason = r.TryGetProperty("reason", out var why) ? why.GetString() : "";
                    Forget();
                    return reason == "nosub" ? RefreshResult.NoSubscription : RefreshResult.Revoked;
            }
        }
        catch { }
        return RefreshResult.Offline;
    }
}
