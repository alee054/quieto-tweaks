using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using static Quieto.Core.Categories;

namespace Quieto.Core;

/// <summary>Azioni una tantum: pulizia e riparazione della rete.</summary>
public static class Actions
{
    public static readonly ActionItem[] All = Build();
    public static ActionItem? Find(string id) => All.FirstOrDefault(a => a.Id == id);

    static string Env(string v) => Environment.ExpandEnvironmentVariables(v);
    static string Local => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static string Roaming => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    static string Win => Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    static string ProgData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    record Target(string Dir, string Pattern = "*", bool Recurse = true, int MinAgeHours = 0);

    record Tally(long Bytes, int Files, int Skipped)
    {
        public override string ToString() => $"{Bytes / 1048576.0:0.0} MB in {Files} file" + (Skipped > 0 ? $" ({Skipped} in uso, saltati)" : "");
    }

    /// <summary>Conta (prova) o cancella i file. Non segue mai i collegamenti di cartelle.</summary>
    static Tally Clean(IEnumerable<Target> targets, bool dry)
    {
        long bytes = 0; int files = 0, skipped = 0;
        foreach (var t in targets)
        {
            if (!Directory.Exists(t.Dir)) continue;
            var opts = new EnumerationOptions
            {
                RecurseSubdirectories = t.Recurse, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
            };
            IEnumerable<string> found;
            try { found = Directory.EnumerateFiles(t.Dir, t.Pattern, opts).ToList(); } catch { continue; }
            var limit = DateTime.Now.AddHours(-t.MinAgeHours);
            foreach (var f in found)
            {
                try
                {
                    var fi = new FileInfo(f);
                    if (t.MinAgeHours > 0 && fi.LastWriteTime > limit) continue;
                    var len = fi.Length;
                    if (!dry) { fi.IsReadOnly = false; fi.Delete(); }
                    bytes += len; files++;
                }
                catch { skipped++; }
            }
            if (!dry && t.Recurse)
                try
                {
                    foreach (var d in Directory.EnumerateDirectories(t.Dir, "*", opts).OrderByDescending(d => d.Length))
                        try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); } catch { }
                }
                catch { }
        }
        return new Tally(bytes, files, skipped);
    }

    static string Cmd(string exe, string args, int timeout = 120_000)
    {
        var r = Sys.Run(Sys.SysExe(exe), args, timeout);
        if (r.ExitCode != 0) throw new InvalidOperationException($"{exe} {args} ha risposto con errore {r.ExitCode}: {Short(r.Output)}");
        return Short(r.Output);
    }
    /// <summary>
    /// «netsh int ip reset» risponde quasi sempre con errore 1: una voce protetta di Windows dà «Access is denied»
    /// anche quando tutto il resto è stato rimesso a posto (verificato nella VM di prova).
    /// Lo considero riuscito se le altre voci sono OK e Windows chiede il riavvio.
    /// </summary>
    static string IpReset()
    {
        var r = Sys.Run(Sys.SysExe("netsh.exe"), "int ip reset", 120_000);
        var lines = r.Output.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("Resetting")).ToList();
        int ok = lines.Count(l => l.EndsWith("OK!")), failed = lines.Count - ok;
        var restart = r.Output.Contains("Restart the computer", StringComparison.OrdinalIgnoreCase) ||
                      r.Output.Contains("Riavviare il computer", StringComparison.OrdinalIgnoreCase);
        if (r.ExitCode == 0 || (restart && ok > 0 && failed <= 2))
            return $"Rimesse a posto {ok} voci" + (failed > 0 ? $" ({failed} protetta da Windows, è normale)" : "") + ". Riavvia il PC.";
        throw new InvalidOperationException($"netsh int ip reset ha risposto con errore {r.ExitCode}: {Short(r.Output)}");
    }

    static string Short(string s) => s.Length > 400 ? s[..400] + "…" : s;

    // ---- Browser: salta quelli aperti.
    static readonly (string Name, string Proc, Func<IEnumerable<Target>> Dirs)[] Browsers =
    {
        ("Chrome", "chrome", () => Profiles(Path.Combine(Local, @"Google\Chrome\User Data"))),
        ("Edge", "msedge", () => Profiles(Path.Combine(Local, @"Microsoft\Edge\User Data"))),
        ("Brave", "brave", () => Profiles(Path.Combine(Local, @"BraveSoftware\Brave-Browser\User Data"))),
        ("Firefox", "firefox", () => FirefoxProfiles()),
    };

    static IEnumerable<Target> Profiles(string root)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var p in Directory.EnumerateDirectories(root))
            foreach (var c in new[] { "Cache", "Code Cache", "GPUCache" })
                yield return new Target(Path.Combine(p, c));
    }
    static IEnumerable<Target> FirefoxProfiles()
    {
        var root = Path.Combine(Local, @"Mozilla\Firefox\Profiles");
        if (!Directory.Exists(root)) yield break;
        foreach (var p in Directory.EnumerateDirectories(root)) yield return new Target(Path.Combine(p, "cache2"));
    }

    static string BrowserCache(bool dry)
    {
        var sb = new StringBuilder();
        foreach (var (name, proc, dirs) in Browsers)
        {
            var list = dirs().ToList();
            if (list.Count == 0) continue;
            if (Process.GetProcessesByName(proc).Length > 0) { sb.AppendLine($"{name}: aperto, saltato. Chiudilo e riprova."); continue; }
            sb.AppendLine($"{name}: {Clean(list, dry)}");
        }
        return sb.Length == 0 ? "Nessun browser trovato." : sb.ToString().Trim();
    }

    // ---- Cestino
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    struct SHQUERYRBINFO { public int cbSize; public long i64Size; public long i64NumItems; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHQueryRecycleBin(string? root, ref SHQUERYRBINFO info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHEmptyRecycleBin(IntPtr hwnd, string? root, uint flags);

    static string RecycleInfo()
    {
        var i = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
        SHQueryRecycleBin(null, ref i);
        return $"{i.i64Size / 1048576.0:0.0} MB in {i.i64NumItems} elementi";
    }

    // ---- File grandi (sola lettura)
    static string LargeFiles()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        var top = Directory.EnumerateFiles(home, "*", opts)
            .Select(f => { try { return new FileInfo(f); } catch { return null; } })
            .Where(f => f is not null && f.Length > 200L * 1048576)
            .OrderByDescending(f => f!.Length).Take(30).ToList();
        if (top.Count == 0) return "Nessun file sopra i 200 MB nella tua cartella utente.";
        return "File più grandi nella tua cartella utente (nessuno è stato toccato):\n" +
               string.Join("\n", top.Select(f => $"{f!.Length / 1073741824.0,6:0.00} GB  {f.FullName}"));
    }

    static ActionItem[] Build() => new ActionItem[]
    {
        // ------------------------------------------------------------- Pulizia
        new() { Id = "clean.usertemp", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = false,
            Name = "File temporanei (tuoi)",
            Description = "Svuota la tua cartella Temp. Salta i file usati nelle ultime 24 ore.",
            WhyNoUndo = "File temporanei: non servono più",
            Plan = () => "Cancellerei " + Clean(new[] { new Target(Path.GetTempPath(), MinAgeHours: 24) }, true),
            Run = () => "Cancellati " + Clean(new[] { new Target(Path.GetTempPath(), MinAgeHours: 24) }, false) },

        new() { Id = "clean.wintemp", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = true,
            Name = "File temporanei di Windows",
            Description = "Svuota C:\\Windows\\Temp. Salta i file usati nelle ultime 24 ore.",
            WhyNoUndo = "File temporanei: non servono più",
            Plan = () => "Cancellerei almeno " + Clean(new[] { new Target(Path.Combine(Win, "Temp"), MinAgeHours: 24) }, true) + " (alcuni file si vedono solo da amministratore)",
            Run = () => "Cancellati " + Clean(new[] { new Target(Path.Combine(Win, "Temp"), MinAgeHours: 24) }, false) },

        new() { Id = "clean.crash", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = true,
            Name = "Rapporti di errore e dump di arresto",
            Description = "Cancella i rapporti di errore di Windows e i file creati dopo una schermata blu.",
            WhyNoUndo = "Sono solo copie di vecchi errori",
            Plan = () => "Cancellerei almeno " + Clean(CrashTargets(), true),
            Run = () => "Cancellati " + Clean(CrashTargets(), false) },

        new() { Id = "clean.browser", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = false,
            Name = "Cache dei browser",
            Description = "Svuota la cache di Chrome, Edge, Brave e Firefox. Password, accessi e cronologia restano. I browser aperti vengono saltati.",
            WhyNoUndo = "La cache si ricrea da sola",
            Plan = () => BrowserCache(true), Run = () => BrowserCache(false) },

        new() { Id = "clean.thumbs", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = false,
            Name = "Anteprime delle immagini",
            Description = "Cancella la cache delle miniature. Utile se le anteprime sono sbagliate. Si ricrea da sola.",
            WhyNoUndo = "Si ricrea da sola",
            Plan = () => "Cancellerei " + Clean(ThumbTargets(), true),
            Run = () => "Cancellati " + Clean(ThumbTargets(), false) },

        new() { Id = "clean.recent", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = false,
            Name = "Elenco dei file recenti",
            Description = "Svuota «Recenti» in Esplora file e gli elenchi della barra delle applicazioni. I file veri non vengono toccati.",
            WhyNoUndo = "Sono solo collegamenti",
            Plan = () => "Cancellerei " + Clean(RecentTargets(), true),
            Run = () => "Cancellati " + Clean(RecentTargets(), false) },

        new() { Id = "clean.recycle", Category = Pulizia, Risk = Risk.Medio, NeedsAdmin = false,
            Name = "Svuota il Cestino",
            Description = "Cancella per sempre i file nel Cestino di tutti i dischi.",
            Confirm = "I file nel Cestino saranno cancellati per sempre. Non si potranno recuperare. Continuare?",
            WhyNoUndo = "Cancellazione definitiva",
            Plan = () => "Svuoterei il Cestino: " + RecycleInfo(),
            Run = () => { var before = RecycleInfo(); SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); return "Cestino svuotato: " + before; } },

        new() { Id = "clean.winupdate", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = true,
            Name = "Resti degli aggiornamenti di Windows",
            Description = "Chiede a Windows (DISM) di togliere i componenti vecchi già sostituiti. Può durare vari minuti.",
            WhyNoUndo = "I componenti tolti erano già sostituiti",
            Plan = () => "Eseguirei: DISM /Online /Cleanup-Image /StartComponentCleanup",
            Run = () => Cmd("dism.exe", "/Online /Cleanup-Image /StartComponentCleanup /NoRestart", 3_600_000) },

        new() { Id = "clean.docache", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = true,
            Name = "Cache di Ottimizzazione recapito",
            Description = "Cancella le copie degli aggiornamenti tenute per condividerle con altri PC.",
            WhyNoUndo = "Sono copie già installate",
            Plan = () => "Eseguirei: Delete-DeliveryOptimizationCache -Force",
            Run = () => { var r = Sys.Ps("Delete-DeliveryOptimizationCache -Force | Out-String"); if (r.ExitCode != 0) throw new InvalidOperationException(r.Output); return "Cache svuotata. " + Short(r.Output); } },

        new() { Id = "clean.largefiles", Category = Pulizia, Risk = Risk.Basso, NeedsAdmin = false,
            Name = "Trova i file più grandi (sola lettura)",
            Description = "Mostra i 30 file più grandi della tua cartella utente. Non cancella niente.",
            WhyNoUndo = "Non cambia niente",
            Plan = () => "Cercherei i file sopra i 200 MB nella tua cartella utente (sola lettura)",
            Run = LargeFiles },

        // ------------------------------------------------------------- Rete
        new() { Id = "net.flushdns", Category = Rete, Risk = Risk.Basso, NeedsAdmin = false,
            Name = "Svuota la cache DNS",
            Description = "Dimentica gli indirizzi dei siti già visitati e li richiede. Aiuta quando un sito non si apre.",
            WhyNoUndo = "Si riempie da sola", Plan = () => "Eseguirei: ipconfig /flushdns",
            Run = () => Cmd("ipconfig.exe", "/flushdns") },

        new() { Id = "net.renew", Category = Rete, Risk = Risk.Basso, NeedsAdmin = true,
            Name = "Chiedi un nuovo indirizzo IP",
            Description = "Lascia l'indirizzo attuale e ne chiede uno nuovo al router. La rete si ferma per qualche secondo.",
            WhyNoUndo = "Il router assegna l'indirizzo", Plan = () => "Eseguirei: ipconfig /release e poi ipconfig /renew",
            Run = () => { Sys.Run(Sys.SysExe("ipconfig.exe"), "/release"); return Cmd("ipconfig.exe", "/renew", 180_000); } },

        new() { Id = "net.arp", Category = Rete, Risk = Risk.Basso, NeedsAdmin = true,
            Name = "Svuota la tabella ARP",
            Description = "Dimentica gli indirizzi dei dispositivi della rete di casa. Aiuta con alcuni conflitti.",
            WhyNoUndo = "Si riempie da sola", Plan = () => "Eseguirei: netsh interface ip delete arpcache",
            Run = () => Cmd("netsh.exe", "interface ip delete arpcache") },

        new() { Id = "net.restartadapter", Category = Rete, Risk = Risk.Basso, NeedsAdmin = true,
            Name = "Riavvia le schede di rete",
            Description = "Spegne e riaccende le schede di rete collegate. Come staccare e riattaccare il cavo.",
            WhyNoUndo = "Le schede tornano accese da sole",
            Plan = () => "Eseguirei: Restart-NetAdapter sulle schede fisiche collegate",
            Run = () => { var r = Sys.Ps("Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | Restart-NetAdapter; 'Fatto'"); if (r.ExitCode != 0) throw new InvalidOperationException(r.Output); return "Schede riavviate."; } },

        new() { Id = "net.winsock", Category = Rete, Risk = Risk.Medio, NeedsAdmin = true,
            Name = "Ripara Winsock",
            Description = "Riporta ai valori iniziali la parte di Windows che apre le connessioni. Serve riavviare. Alcune VPN vanno reinstallate.",
            Confirm = "Dopo dovrai riavviare il PC. Alcune VPN o antivirus potrebbero dover essere reinstallati. Continuare?",
            WhyNoUndo = "Riporta Windows ai valori iniziali", Plan = () => "Eseguirei: netsh winsock reset",
            Run = () => Cmd("netsh.exe", "winsock reset") + "\nRiavvia il PC." },

        new() { Id = "net.ipreset", Category = Rete, Risk = Risk.Medio, NeedsAdmin = true,
            Name = "Ripara TCP/IP",
            Description = "Riporta ai valori iniziali le impostazioni di rete. Serve riavviare. Un IP impostato a mano va rimesso.",
            Confirm = "Dopo dovrai riavviare il PC. Se hai un indirizzo IP o DNS impostato a mano, dovrai rimetterlo. Continuare?",
            WhyNoUndo = "Riporta Windows ai valori iniziali", Plan = () => "Eseguirei: netsh int ip reset",
            Run = IpReset },
    };

    static IEnumerable<Target> CrashTargets() => new[]
    {
        new Target(Path.Combine(Win, "Minidump")),
        new Target(Win, "MEMORY.DMP", Recurse: false),
        new Target(Path.Combine(ProgData, @"Microsoft\Windows\WER\ReportArchive")),
        new Target(Path.Combine(ProgData, @"Microsoft\Windows\WER\ReportQueue")),
        new Target(Path.Combine(Win, @"Logs\CBS"), "*.log", Recurse: false, MinAgeHours: 24 * 7),
    };

    static IEnumerable<Target> ThumbTargets() => new[]
    {
        new Target(Path.Combine(Local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db", Recurse: false),
    };

    static IEnumerable<Target> RecentTargets() => new[]
    {
        new Target(Path.Combine(Roaming, @"Microsoft\Windows\Recent"), "*.lnk", Recurse: false),
        new Target(Path.Combine(Roaming, @"Microsoft\Windows\Recent\AutomaticDestinations"), Recurse: false),
        new Target(Path.Combine(Roaming, @"Microsoft\Windows\Recent\CustomDestinations"), Recurse: false),
    };
}
