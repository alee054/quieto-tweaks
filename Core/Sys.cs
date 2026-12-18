using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Quieto.Core;

/// <summary>Piccoli aiuti per eseguire programmi di Windows e sapere chi siamo.</summary>
public static class Sys
{
    public static bool IsAdmin()
    {
        using var id = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
    }

    public static string DataDir
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quieto");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public record RunResult(int ExitCode, string Output);

    /// <summary>Esegue un programma di sistema con argomenti fissi e aspetta la fine.</summary>
    public static RunResult Run(string exe, string args, int timeoutMs = 120_000)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Non riesco ad avviare {exe}");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(true); } catch { }
            throw new TimeoutException($"{exe} non ha risposto in tempo.");
        }
        return new RunResult(p.ExitCode, (outTask.Result + errTask.Result).Trim());
    }

    /// <summary>Mette un testo tra apici singoli per PowerShell, in modo sicuro.</summary>
    public static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>
    /// Esegue uno script PowerShell 5.1. Lo script è sempre scritto nel programma;
    /// i dati variabili entrano solo come stringhe tra apici (PsQuote).
    /// </summary>
    public static RunResult Ps(string script, int timeoutMs = 120_000)
    {
        var full = "$ErrorActionPreference='Stop';$ProgressPreference='SilentlyContinue';" +
                   "[Console]::OutputEncoding=[Text.Encoding]::UTF8;" + script;
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        var exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        var r = Run(exe, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {b64}", timeoutMs);
        return r with { Output = DecodeClixml(r.Output) };
    }

    /// <summary>
    /// PowerShell, quando l'uscita è rediretta, scrive gli errori in formato CLIXML («#&lt; CLIXML ...»).
    /// Qui li trasformo in testo normale, così i messaggi per l'utente sono leggibili.
    /// </summary>
    public static string DecodeClixml(string s)
    {
        var i = s.IndexOf("#< CLIXML", StringComparison.Ordinal);
        if (i < 0) return s;
        var before = s[..i].Trim();
        var errors = System.Text.RegularExpressions.Regex.Matches(s[i..], "<S S=\"Error\">(.*?)</S>", System.Text.RegularExpressions.RegexOptions.Singleline)
            .Select(m => System.Net.WebUtility.HtmlDecode(m.Groups[1].Value)
                .Replace("_x000D_", "").Replace("_x000A_", "\n"))
            .Where(l => l.Trim().Length > 0);
        var text = string.Join("", errors).Trim();
        return (before.Length > 0 ? before + "\n" : "") + text;
    }

    public static string SysExe(string name) => Path.Combine(Environment.SystemDirectory, name);

    [StructLayout(LayoutKind.Sequential)]
    struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public int BatteryLifeTime, BatteryFullLifeTime;
    }
    [DllImport("kernel32.dll")] static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS s);

    /// <summary>True se il PC ha una batteria (portatile).</summary>
    public static bool HasBattery()
    {
        if (!GetSystemPowerStatus(out var s)) return false;
        return s.BatteryFlag != 128 && s.BatteryFlag != 255;
    }
}
