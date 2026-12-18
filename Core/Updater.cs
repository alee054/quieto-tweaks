using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Quieto.Core;

/// <summary>
/// Controlla su GitHub se c'è una versione nuova e, se l'utente vuole, la installa.
/// Legge solo l'ultima "release" pubblica della repository. Nessun dato del PC viene inviato:
/// la richiesta è un normale download della pagina pubblica delle release.
/// </summary>
public static class Updater
{
    /// <summary>"proprietario/nome" della repository GitHub.</summary>
    public const string Repo = "alee054/quieto-tweaks";
    public const string ExeAsset = "Quieto.exe";
    public const string HashAsset = "Quieto.exe.sha256";

    public record Release(Version Version, string Tag, string Notes, string ExeUrl, string HashUrl, string PageUrl);

    public static Version Current =>
        typeof(Updater).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(1, 0, 0);

    static HttpClient NewClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Quieto-updater");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return c;
    }

    /// <summary>Null se non c'è niente di nuovo (o se la release non ha i file giusti).</summary>
    public static async Task<Release?> CheckAsync()
    {
        using var c = NewClient();
        var json = JsonNode.Parse(await c.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"))!;
        var tag = json["tag_name"]?.GetValue<string>() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return null;
        v = new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
        if (v <= Current) return null;

        string? exe = null, hash = null;
        foreach (var a in json["assets"]?.AsArray() ?? new JsonArray())
        {
            var name = a?["name"]?.GetValue<string>();
            var url = a?["browser_download_url"]?.GetValue<string>();
            if (name == ExeAsset) exe = url;
            if (name == HashAsset) hash = url;
        }
        if (exe is null || hash is null) return null;
        return new Release(v, tag, json["body"]?.GetValue<string>() ?? "", exe, hash,
                           json["html_url"]?.GetValue<string>() ?? $"https://github.com/{Repo}/releases");
    }

    /// <summary>
    /// Scarica, controlla l'impronta SHA-256 e prepara la sostituzione.
    /// Poi Quieto si chiude, un piccolo script aspetta, mette il file nuovo al posto del vecchio e lo riapre.
    /// Il vecchio exe resta accanto come "Quieto.old.exe" finché l'aggiornamento non riesce.
    /// </summary>
    public static async Task PrepareAndRestartAsync(Release r, IProgress<string>? progress = null)
    {
        var current = Environment.ProcessPath ?? throw new InvalidOperationException("Non trovo il file di Quieto.");
        var dir = Path.GetDirectoryName(current)!;

        // La cartella deve essere scrivibile, altrimenti non possiamo sostituire il file.
        var probe = Path.Combine(dir, ".quieto-scrittura");
        try { File.WriteAllText(probe, ""); File.Delete(probe); }
        catch { throw new InvalidOperationException($"Non posso scrivere in {dir}. Sposta Quieto.exe in una cartella tua (es. Documenti) e riprova."); }

        using var c = NewClient();
        progress?.Report("Scarico l'impronta di controllo…");
        var hashText = (await c.GetStringAsync(r.HashUrl)).Trim();
        var expected = hashText.Split(' ', '\t', '\r', '\n')[0].ToUpperInvariant();
        if (expected.Length != 64) throw new InvalidOperationException("Il file di controllo della release non è valido.");

        var tmp = Path.Combine(Path.GetTempPath(), $"Quieto-{r.Version}.exe");
        progress?.Report($"Scarico Quieto {r.Version}…");
        using (var resp = await c.GetAsync(r.ExeUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(tmp);
            await resp.Content.CopyToAsync(fs);
        }

        progress?.Report("Controllo che il file sia integro…");
        string actual;
        await using (var fs = File.OpenRead(tmp))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(fs));
        if (actual != expected)
        {
            File.Delete(tmp);
            throw new InvalidOperationException("Il file scaricato non corrisponde all'impronta della release. Aggiornamento annullato.");
        }

        // Script di sostituzione: aspetta che Quieto si chiuda, scambia i file, riapre.
        var pid = Environment.ProcessId;
        var old = Path.Combine(dir, "Quieto.old.exe");
        var script = Path.Combine(Path.GetTempPath(), "quieto-aggiorna.ps1");
        static string Q(string x) => x.Replace("'", "''");
        string qOld = Q(old), qCur = Q(current), qTmp = Q(tmp);
        File.WriteAllText(script, $$"""
            $ErrorActionPreference = 'Stop'
            try { Wait-Process -Id {{pid}} -Timeout 60 } catch {}
            Start-Sleep -Milliseconds 500
            Remove-Item -LiteralPath '{{qOld}}' -Force -ErrorAction SilentlyContinue
            Move-Item -LiteralPath '{{qCur}}' -Destination '{{qOld}}' -Force
            try {
                Move-Item -LiteralPath '{{qTmp}}' -Destination '{{qCur}}' -Force
                Start-Process -FilePath '{{qCur}}'
            } catch {
                Move-Item -LiteralPath '{{qOld}}' -Destination '{{qCur}}' -Force
                Start-Process -FilePath '{{qCur}}'
            }
            """);
        Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        });
    }

    /// <summary>Toglie il vecchio exe lasciato dall'aggiornamento precedente.</summary>
    public static void CleanupOld()
    {
        try
        {
            var dir = Path.GetDirectoryName(Environment.ProcessPath ?? "");
            if (!string.IsNullOrEmpty(dir)) File.Delete(Path.Combine(dir, "Quieto.old.exe"));
        }
        catch { /* non importante */ }
    }
}
