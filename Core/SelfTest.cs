using System.Text;

namespace Quieto.Core;

/// <summary>
/// Test automatico, SOLO per la macchina virtuale di prova (Quieto.exe --selftest report.md).
/// Per ogni tweak: legge, applica, controlla, annulla, controlla che tutto sia tornato com'era.
/// Poi prova il punto di ripristino, «Annulla tutto» e le azioni.
/// </summary>
public static class SelfTest
{
    public static int Run(string reportPath, string? only = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Quieto – test automatico ({DateTime.Now:yyyy-MM-dd HH:mm})");
        sb.AppendLine();
        sb.AppendLine($"PC: {Environment.MachineName}, Windows {Environment.OSVersion.Version}, amministratore: {Sys.IsAdmin()}, batteria: {Sys.HasBattery()}");
        sb.AppendLine();
        if (!File.Exists(@"C:\QuietoTestVM.txt"))
        {
            File.WriteAllText(reportPath, "Rifiutato: il test automatico gira solo nella macchina virtuale di prova (manca C:\\QuietoTestVM.txt).");
            return 9;
        }
        int ok = 0, ko = 0, skip = 0;

        // 1) Punto di ripristino, due volte di fila (verifica che il limite di 24 ore venga gestito).
        if (only is null) {
        sb.AppendLine("## Punto di ripristino");
        sb.AppendLine("| Prova | Esito | Dettagli |\n|---|---|---|");
        try { var m = Worker.EnableRestore(); sb.AppendLine($"| Accendi Protezione sistema su C: | ✅ | {Md(m)} |"); ok++; }
        catch (Exception e) { sb.AppendLine($"| Accendi Protezione sistema su C: | ❌ | {Md(e.Message)} |"); ko++; }
        var freqBefore = ReadFreq();
        for (int i = 1; i <= 2; i++)
        {
            try { var m = Worker.CreateRestorePoint(); sb.AppendLine($"| Creazione {i} | ✅ | {Md(m)} |"); ok++; }
            catch (Exception e) { sb.AppendLine($"| Creazione {i} | ❌ | {Md(e.Message)} |"); ko++; }
        }
        var freqAfter = ReadFreq();
        var same = freqBefore == freqAfter;
        sb.AppendLine($"| Limite 24h rimesso com'era | {(same ? "✅" : "❌")} | prima: {freqBefore}, dopo: {freqAfter} |");
        if (same) ok++; else ko++;
        sb.AppendLine();

        }
        // 2) Ogni tweak: applica + annulla.
        sb.AppendLine("## Tweak (applica → controlla → annulla → controlla)");
        sb.AppendLine("| Tweak | Prima | Dopo Applica | Dopo Annulla | Esito |\n|---|---|---|---|---|");
        foreach (var t in Catalog.Tweaks.Where(x => only is null || only.Split(',').Any(p => x.Id.StartsWith(p))))
        {
            if (t.DesktopOnly && Sys.HasBattery()) { sb.AppendLine($"| {t.Name} | – | – | – | ⚪ saltato (batteria) |"); skip++; continue; }
            List<OpReading> r0;
            try { r0 = t.Ops.Select(o => o.Read()).ToList(); }
            catch (Exception e) { sb.AppendLine($"| {t.Name} | lettura fallita | – | – | ❌ {Md(e.Message)} |"); ko++; continue; }
            if (r0.All(r => !r.Available)) { sb.AppendLine($"| {t.Name} | {Cur(r0)} | – | – | ⚪ non disponibile in questa VM |"); skip++; continue; }
            if (r0.Where(r => r.Available).All(r => r.IsDesired)) { sb.AppendLine($"| {t.Name} | {Cur(r0)} | – | – | ⚪ già attivo in partenza |"); skip++; continue; }

            string after = "", back = "", verdict;
            try
            {
                var backups = Worker.ApplyLocal(t);
                var r1 = t.Ops.Select(o => o.Read()).ToList();
                after = Cur(r1);
                var applied = r1.Where(r => r.Available).All(r => r.IsDesired);
                Worker.RevertLocal(t, backups);
                var r2 = t.Ops.Select(o => o.Read()).ToList();
                back = Cur(r2);
                var restored = r0.Select(r => r.Current).SequenceEqual(r2.Select(r => r.Current));
                verdict = applied && restored ? "✅" : $"❌ {(applied ? "" : "non applicato del tutto. ")}{(restored ? "" : "non tornato com'era.")}";
            }
            catch (Exception e) { verdict = "❌ " + e.Message; }
            if (verdict == "✅") ok++; else ko++;
            sb.AppendLine($"| {t.Name} | {Md(Cur(r0))} | {Md(after)} | {Md(back)} | {Md(verdict)} |");
        }
        sb.AppendLine();

        if (only is null) {
        // 3) Annulla tutto tramite il motore vero (stato su disco, ordine inverso).
        sb.AppendLine("## Annulla tutto");
        try
        {
            var engine = new Engine();
            var ids = new[] { "perf.transparency", "priv.adid", "net.deliveryopt", "perf.hags" };
            var before = ids.ToDictionary(id => id, id => Cur(Catalog.Find(id)!.Ops.Select(o => o.Read()).ToList()));
            var res = engine.Execute(ids.Select(id => new WorkTask(Kinds.Apply, id)).ToList());
            var applyOk = res.Where(r => r.Kind == Kinds.Apply).All(r => r.Ok);
            var undo = engine.State.Applied.Values.OrderByDescending(r => r.Order).Select(r => new WorkTask(Kinds.Revert, r.Id, r.Backups)).ToList();
            var res2 = engine.Execute(undo);
            var after = ids.ToDictionary(id => id, id => Cur(Catalog.Find(id)!.Ops.Select(o => o.Read()).ToList()));
            var good = applyOk && res2.All(r => r.Ok) && ids.All(id => before[id] == after[id]) && engine.State.Applied.Count == 0;
            sb.AppendLine($"Applicati 4 tweak con il motore, poi «Annulla tutto»: {(good ? "✅ tutto tornato com'era" : "❌ qualcosa non torna")}");
            foreach (var r in res.Concat(res2)) sb.AppendLine($"- {r.Kind} {r.Id}: {(r.Ok ? "ok" : "ERRORE " + r.Message)}");
            if (good) ok++; else ko++;
        }
        catch (Exception e) { sb.AppendLine("❌ " + e.Message); ko++; }
        sb.AppendLine();

        // 4) Azioni: prima l'anteprima, poi l'esecuzione vera (la VM è usa e getta).
        sb.AppendLine("## Azioni una tantum");
        sb.AppendLine("| Azione | Anteprima (modalità prova) | Esecuzione | Esito |\n|---|---|---|---|");
        foreach (var a in Actions.All)
        {
            string plan, run, verdict;
            try { plan = a.Plan(); } catch (Exception e) { plan = "errore: " + e.Message; }
            try { run = a.Run(); verdict = "✅"; ok++; }
            catch (Exception e) { run = e.Message; verdict = "❌"; ko++; }
            sb.AppendLine($"| {a.Name} | {Md(First(plan))} | {Md(First(run))} | {verdict} |");
        }
        sb.AppendLine();
        }
        if (only is null || only == "startup") {
        // 5) Avvio automatico: voci finte create solo per il test, poi cancellate.
        sb.AppendLine("## Avvio automatico (voci di prova)");
        sb.AppendLine("| Voce | Spegni | Riaccendi | Annulla (originale) | Esito |\n|---|---|---|---|---|");
        const string RunK = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Run32K = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
        var folderFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "QuietoProvaCartella.cmd");
        Microsoft.Win32.RegistryKey H(bool m) => Microsoft.Win32.RegistryKey.OpenBaseKey(m ? Microsoft.Win32.RegistryHive.LocalMachine : Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryView.Registry64);
        void Put(bool m, string k, string n) { using var h = H(m); using var key = h.CreateSubKey(k, true); key.SetValue(n, @"""C:\Windows\System32\notepad.exe"" /quieto-prova"); }
        void Del(bool m, string k, string n) { using var h = H(m); using (var key = h.OpenSubKey(k, true)) key?.DeleteValue(n, false);
            using var a = h.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\" + (k == Run32K ? "Run32" : "Run"), true); a?.DeleteValue(n, false); }
        try
        {
            Put(false, RunK, "QuietoProvaUtente"); Put(true, RunK, "QuietoProvaPC"); Put(true, Run32K, "QuietoProva32");
            File.WriteAllText(folderFile, "@rem prova di Quieto");
            var keys = new[] { "U|Run|QuietoProvaUtente", "M|Run|QuietoProvaPC", "M|Run32|QuietoProva32", "U|Folder|QuietoProvaCartella.cmd" };
            var engine = new Engine();
            foreach (var key in keys)
            {
                var it0 = Startup.Find(key);
                if (it0 is null) { sb.AppendLine($"| {key} | – | – | – | ❌ voce non trovata nell'elenco |"); ko++; continue; }
                var raw0 = Startup.ReadRaw(it0);
                var r1 = engine.Execute(new() { new WorkTask(Kinds.StartupOff, key) });
                var off = Startup.Find(key)!.Enabled == false && r1.All(r => r.Ok);
                var r2 = engine.Execute(new() { new WorkTask(Kinds.StartupOn, key) });
                var on = Startup.Find(key)!.Enabled && r2.All(r => r.Ok);
                var saved = engine.State.Startup.GetValueOrDefault(key)?.Backup;
                var r3 = saved is null ? new List<WorkResult>() : engine.Execute(new() { new WorkTask(Kinds.StartupRestore, key, new() { saved }) });
                var back = saved is not null && Startup.ReadRaw(Startup.Find(key)!) == raw0 && r3.All(r => r.Ok) && !engine.State.Startup.ContainsKey(key);
                var good = off && on && back;
                if (good) ok++; else ko++;
                var errs = string.Join(" ", r1.Concat(r2).Concat(r3).Where(r => !r.Ok).Select(r => r.Message));
                sb.AppendLine($"| {key} | {(off ? "spenta" : "NO")} | {(on ? "accesa" : "NO")} | {(back ? $"tornata a «{raw0}»" : "NO")} | {(good ? "✅" : "❌ " + Md(errs))} |");
            }
            var prot = Startup.List().FirstOrDefault(i => i.Protected);
            if (prot is not null)
            {
                var r = engine.Execute(new() { new WorkTask(Kinds.StartupOff, prot.Key) });
                var refused = r.Any(x => x.Kind == Kinds.StartupOff && !x.Ok) && Startup.Find(prot.Key)!.Enabled;
                sb.AppendLine($"| {prot.Name} (protetta) | rifiutata: {refused} | – | – | {(refused ? "✅" : "❌")} |");
                if (refused) ok++; else ko++;
            }
        }
        catch (Exception e) { sb.AppendLine($"| errore | | | | ❌ {Md(e.Message)} |"); ko++; }
        finally
        {
            try { Del(false, RunK, "QuietoProvaUtente"); Del(true, RunK, "QuietoProvaPC"); Del(true, Run32K, "QuietoProva32"); File.Delete(folderFile);
                  using var h = H(false); using var a = h.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder", true); a?.DeleteValue("QuietoProvaCartella.cmd", false); } catch { }
        }
        sb.AppendLine();

        // 6) RAM (sola lettura)
        try
        {
            var (progs, total) = Memory.Snapshot();
            var good = total > 20 && progs.Count > 5 && progs[0].Bytes > 0;
            sb.AppendLine($"## Cosa usa la RAM\n{(good ? "✅" : "❌")} {total} processi in {progs.Count} programmi. Primi 5: " +
                string.Join(", ", progs.Take(5).Select(p => $"{p.Name} {p.Bytes >> 20} MB ×{p.Processes}")));
            if (good) ok++; else ko++;
        }
        catch (Exception e) { sb.AppendLine("## Cosa usa la RAM\n❌ " + e.Message); ko++; }
        sb.AppendLine();
        }        sb.AppendLine($"**Totale: {ok} riusciti, {ko} falliti, {skip} saltati.**");
        File.WriteAllText(reportPath, sb.ToString());
        return ko == 0 ? 0 : 1;
    }

    static string ReadFreq()
    {
        using var b = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
        using var k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore");
        return k?.GetValue("SystemRestorePointCreationFrequency")?.ToString() ?? "assente";
    }

    static string Cur(List<OpReading> r) => string.Join("; ", r.Select(x => x.Current));
    static string First(string s) { var l = s.Split('\n')[0]; return l.Length > 120 ? l[..120] + "…" : l; }
    static string Md(string s) => s.Replace("|", "/").Replace("\r", "").Replace("\n", " ");
}



