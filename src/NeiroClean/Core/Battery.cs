using System.Diagnostics;
using System.IO;
using System.Xml.Linq;

namespace NeiroClean.Core;

/// <summary>Состояние батареи ноутбука по отчёту Windows (powercfg /batteryreport).</summary>
public sealed class BatteryInfo
{
    public bool Present { get; init; }
    /// <summary>Проектная ёмкость, мВт·ч (новая батарея).</summary>
    public long DesignMWh { get; init; }
    /// <summary>Ёмкость при полной зарядке сейчас, мВт·ч.</summary>
    public long FullMWh { get; init; }
    public int Cycles { get; init; }
    public int Count { get; init; }
    public DateTime CheckedAt { get; init; } = DateTime.Now;

    public bool HasCapacity => Present && DesignMWh > 0 && FullMWh > 0;
    /// <summary>Сколько осталось от новой батареи, %.</summary>
    public double Percent => HasCapacity ? Math.Min(100.0, 100.0 * FullMWh / DesignMWh) : 0;
}

public static class Battery
{
    public static BatteryInfo Read()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "neiroclean_battery_" + Guid.NewGuid().ToString("N") + ".xml");
        try
        {
            var psi = new ProcessStartInfo("powercfg.exe", $"/batteryreport /xml /output \"{tmp}\"")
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
            if (!p.WaitForExit(60_000))
            {
                try { p.Kill(true); } catch { }
                return new BatteryInfo { Present = false };
            }
            if (!File.Exists(tmp)) return new BatteryInfo { Present = false };

            var doc = XDocument.Load(tmp);
            long design = 0, full = 0;
            int cycles = 0, count = 0;
            foreach (var b in doc.Descendants().Where(e => e.Name.LocalName == "Battery" && e.Parent?.Name.LocalName == "Batteries"))
            {
                count++;
                design += Num(b, "DesignCapacity");
                full += Num(b, "FullChargeCapacity");
                cycles = Math.Max(cycles, (int)Num(b, "CycleCount"));
            }
            return new BatteryInfo { Present = count > 0, DesignMWh = design, FullMWh = full, Cycles = cycles, Count = count };
        }
        catch (Exception e)
        {
            Cleaner.Log("Батарея: " + e.Message);
            return new BatteryInfo { Present = false };
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static long Num(XElement b, string name)
    {
        var el = b.Elements().FirstOrDefault(e => e.Name.LocalName == name);
        return el != null && long.TryParse(el.Value.Trim(), out var v) ? v : 0;
    }
}
