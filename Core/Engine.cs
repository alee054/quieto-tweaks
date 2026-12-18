using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace Quieto.Core;

// ---------------------------------------------------------------------------------------------
// Stato salvato su disco: quali tweak hai applicato e i valori originali.
// ---------------------------------------------------------------------------------------------
public sealed class AppliedRecord
{
    public string Id { get; set; } = "";
    public DateTime At { get; set; }
    public long Order { get; set; }
    public List<string> Backups { get; set; } = new();
}

public sealed class StartupRecord
{
    public string Name { get; set; } = "";
    public string Backup { get; set; } = "";
    public long Order { get; set; }
}

public sealed class AppState
{
    public long NextOrder { get; set; } = 1;
    public DateTime? LastRestorePoint { get; set; }
    public Dictionary<string, AppliedRecord> Applied { get; set; } = new();
    /// <summary>Voci di avvio cambiate da Quieto: chiave → valore originale (per «Annulla»).</summary>
    public Dictionary<string, StartupRecord> Startup { get; set; } = new();

    static string FilePath => Path.Combine(Sys.DataDir, "stato.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppState Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<AppState>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception e)
        {
            // Non buttiamo via un file rovinato: lo teniamo da parte.
            var bad = FilePath + ".rovinato-" + DateTime.Now.ToString("yyyyMMddHHmmss");
            try { File.Copy(FilePath, bad); } catch { }
            Log.Write($"ATTENZIONE: stato.json illeggibile ({e.Message}). Copia salvata in {bad}.");
            return new();
        }
    }

    public void Save()
    {
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, FilePath, true);
    }
}

// ---------------------------------------------------------------------------------------------
// Registro delle modifiche
// ---------------------------------------------------------------------------------------------
public static class Log
{
    public static string FilePath => Path.Combine(Sys.DataDir, "registro.log");
    public static event Action<string>? Line;
    static readonly object Lock = new();

    public static void Write(string msg)
    {
        var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}";
        lock (Lock) File.AppendAllText(FilePath, line + Environment.NewLine);
        Line?.Invoke(line);
    }

    public static string ReadAll() => File.Exists(FilePath) ? File.ReadAllText(FilePath) : "";
}

// ---------------------------------------------------------------------------------------------
// Lavoro da fare: lo esegue questo processo o l'helper con permessi di amministratore.
// ---------------------------------------------------------------------------------------------
public sealed record WorkTask(string Kind, string Id, List<string>? Backups = null);
public sealed record WorkResult(string Kind, string Id, bool Ok, string Message, List<string>? Backups = null);
public sealed record WorkRequest(List<WorkTask> Tasks);

public static class Kinds
{
    public const string Restore = "restore";          // crea punto di ripristino
    public const string EnableRestore = "enable-restore"; // accende la protezione su C:
    public const string Apply = "apply";
    public const string Revert = "revert";
    public const string Action = "action";
    public const string StartupOff = "startup-off";      // spegne una voce di avvio
    public const string StartupOn = "startup-on";        // la riaccende
    public const string StartupRestore = "startup-restore"; // rimette il valore originale
    public static bool IsChange(string k) => k is Apply or StartupOff or StartupOn;
}

public enum StatusKind { Unknown, Active, Inactive, Partial, Unavailable }
public sealed record TweakStatus(StatusKind Kind, string Text, bool CanApply, string Detail);

public sealed class Engine
{
    public AppState State { get; } = AppState.Load();
    bool _restoreDoneThisSession;

    // ----------------------------------------------------------------- lettura stato
    public TweakStatus Read(Tweak t)
    {
        if (t.DesktopOnly && Sys.HasBattery())
            return new(StatusKind.Unavailable, "Non adatto: questo PC ha una batteria", false, "");
        var lines = new List<string>();
        int avail = 0, desired = 0;
        foreach (var op in t.Ops)
        {
            try
            {
                var r = op.Read();
                lines.Add($"• {op.Describe()}: {r.Current}" + (r.Note is null ? "" : $" ({r.Note})"));
                if (!r.Available) continue;
                avail++;
                if (r.IsDesired) desired++;
            }
            catch (Exception e) { lines.Add($"• {op.Describe()}: non leggibile ({e.Message})"); }
        }
        var detail = string.Join("\n", lines);
        if (avail == 0) return new(StatusKind.Unavailable, "Non disponibile su questo PC", false, detail);
        if (desired == avail) return new(StatusKind.Active, "Attivo", false, detail);
        if (desired == 0) return new(StatusKind.Inactive, "Non attivo", true, detail);
        return new(StatusKind.Partial, "In parte", true, detail);
    }

    // ----------------------------------------------------------------- modalità prova
    public string Plan(IEnumerable<WorkTask> tasks)
    {
        var lines = new List<string>();
        var list = tasks.ToList();
        if (list.Any(x => Kinds.IsChange(x.Kind)) && !_restoreDoneThisSession)
            lines.Add("1) Creerei un punto di ripristino di Windows (servono i permessi di amministratore).");
        foreach (var w in list)
        {
            switch (w.Kind)
            {
                case Kinds.Apply:
                {
                    var t = Catalog.Find(w.Id)!;
                    lines.Add($"▶ Applicherei «{t.Name}»" + (t.NeedsAdmin ? " (con permessi di amministratore)" : ""));
                    foreach (var op in t.Ops)
                        try { lines.Add("   " + op.PlanApply(op.Read())); }
                        catch (Exception e) { lines.Add($"   {op.Describe()}: non leggibile ({e.Message})"); }
                    break;
                }
                case Kinds.Revert:
                {
                    var t = Catalog.Find(w.Id)!;
                    lines.Add($"◀ Annullerei «{t.Name}»");
                    for (int i = t.Ops.Length - 1; i >= 0; i--)
                        lines.Add("   " + (w.Backups is { } b && i < b.Count ? t.Ops[i].PlanRevert(b[i]) : t.Ops[i].Describe() + ": nessuna copia salvata"));
                    break;
                }
                case Kinds.Action:
                {
                    var a = Actions.Find(w.Id)!;
                    lines.Add($"▶ Eseguirei «{a.Name}»");
                    try { lines.Add("   " + a.Plan().Replace("\n", "\n   ")); }
                    catch (Exception e) { lines.Add($"   (stima non disponibile: {e.Message})"); }
                    break;
                }
                case Kinds.StartupOff or Kinds.StartupOn or Kinds.StartupRestore:
                {
                    var it = Startup.Find(w.Id);
                    var verb = w.Kind == Kinds.StartupOff ? "Spegnerei" : w.Kind == Kinds.StartupOn ? "Riaccenderei" : "Rimetterei com'era";
                    lines.Add($"▶ {verb} l'avvio automatico di «{it?.Name ?? w.Id}»" + (it?.Machine == true ? " (con permessi di amministratore)" : ""));
                    if (it is not null) lines.Add($"   Registro {(it.Machine ? "HKLM" : "HKCU")}\\{it.ApprovedPath}: il programma resta installato, cambia solo l'interruttore di avvio.");
                    break;
                }
                case Kinds.Restore: lines.Add("▶ Creerei un punto di ripristino di Windows"); break;
                case Kinds.EnableRestore: lines.Add("▶ Accenderei la Protezione sistema sul disco C:"); break;
            }
        }
        lines.Add("");
        lines.Add("MODALITÀ PROVA: non ho cambiato niente.");
        return string.Join("\n", lines);
    }

    // ----------------------------------------------------------------- esecuzione
    static bool NeedsAdmin(WorkTask w) => w.Kind switch
    {
        Kinds.Restore or Kinds.EnableRestore => true,
        Kinds.Apply or Kinds.Revert => Catalog.Find(w.Id)!.NeedsAdmin,
        Kinds.Action => Actions.Find(w.Id)!.NeedsAdmin,
        Kinds.StartupOff or Kinds.StartupOn or Kinds.StartupRestore => Startup.Find(w.Id)?.Machine ?? false,
        _ => true,
    };

    /// <summary>
    /// Esegue i lavori. Se c'è almeno un "applica" e in questa sessione non è ancora stato creato
    /// un punto di ripristino, lo crea per primo: se fallisce, non fa nient'altro.
    /// </summary>
    public List<WorkResult> Execute(List<WorkTask> tasks, Func<string, bool>? confirmStop = null)
    {
        var results = new List<WorkResult>();
        var work = new List<WorkTask>(tasks);
        if (work.Any(w => Kinds.IsChange(w.Kind)) && !_restoreDoneThisSession)
            work.Insert(0, new WorkTask(Kinds.Restore, "restore"));

        var admin = work.Where(NeedsAdmin).ToList();
        var user = work.Where(w => !NeedsAdmin(w)).ToList();

        if (admin.Count > 0)
        {
            List<WorkResult> adminResults;
            try
            {
                adminResults = Sys.IsAdmin() ? Worker.RunTasks(admin) : RunElevated(admin);
            }
            catch (Exception e)
            {
                Log.Write("Permessi di amministratore non ottenuti: " + e.Message);
                return work.Select(w => new WorkResult(w.Kind, w.Id, false, e.Message)).ToList();
            }
            results.AddRange(adminResults);
            var restore = adminResults.FirstOrDefault(r => r.Kind == Kinds.Restore);
            if (restore is not null && !restore.Ok)
            {
                // Punto di ripristino fallito: ci fermiamo anche per i lavori del tuo account.
                results.AddRange(user.Select(w => new WorkResult(w.Kind, w.Id, false, "Saltato: il punto di ripristino non è stato creato.")));
                Record(results);
                return results;
            }
        }
        results.AddRange(Worker.RunTasks(user));
        Record(results);
        return results;
    }

    void Record(List<WorkResult> results)
    {
        foreach (var r in results)
        {
            var name = r.Kind switch
            {
                Kinds.Apply or Kinds.Revert => Catalog.Find(r.Id)?.Name ?? r.Id,
                Kinds.Action => Actions.Find(r.Id)?.Name ?? r.Id,
                Kinds.Restore => "Punto di ripristino",
                Kinds.StartupOff or Kinds.StartupOn or Kinds.StartupRestore => "avvio di " + (Startup.Find(r.Id)?.Name ?? r.Id),
                _ => r.Id,
            };
            var verb = r.Kind switch
            {
                Kinds.Apply => "APPLICATO", Kinds.Revert => "ANNULLATO", Kinds.Action => "ESEGUITO",
                Kinds.Restore => "CREATO", Kinds.EnableRestore => "ACCESO",
                Kinds.StartupOff => "SPENTO", Kinds.StartupOn => "RIACCESO", Kinds.StartupRestore => "RIMESSO COM'ERA", _ => r.Kind,
            };
            Log.Write(r.Ok ? $"{verb}: {name}. {r.Message}".TrimEnd() : $"ERRORE ({r.Kind}) {name}: {r.Message}");

            if (!r.Ok) continue;
            switch (r.Kind)
            {
                case Kinds.Restore:
                    _restoreDoneThisSession = true;
                    State.LastRestorePoint = DateTime.Now;
                    break;
                case Kinds.Apply:
                    State.Applied[r.Id] = new AppliedRecord { Id = r.Id, At = DateTime.Now, Order = State.NextOrder++, Backups = r.Backups ?? new() };
                    break;
                case Kinds.Revert:
                    State.Applied.Remove(r.Id);
                    break;
                case Kinds.StartupOff or Kinds.StartupOn:
                    // Teniamo solo il PRIMO originale: è quello da rimettere con «Annulla».
                    if (!State.Startup.ContainsKey(r.Id) && r.Backups is [var orig, ..])
                        State.Startup[r.Id] = new StartupRecord { Name = Startup.Find(r.Id)?.Name ?? r.Id, Backup = orig, Order = State.NextOrder++ };
                    break;
                case Kinds.StartupRestore:
                    State.Startup.Remove(r.Id);
                    break;
            }
        }
        State.Save();
    }

    /// <summary>Avvia l'helper con la richiesta di Windows (UAC) e aspetta il risultato.</summary>
    static List<WorkResult> RunElevated(List<WorkTask> tasks)
    {
        var jobs = Path.Combine(Sys.DataDir, "jobs");
        Directory.CreateDirectory(jobs);
        var req = Path.Combine(jobs, Guid.NewGuid().ToString("N") + ".json");
        var outPath = req + ".out";
        File.WriteAllText(req, JsonSerializer.Serialize(new WorkRequest(tasks)));
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, $"--worker \"{req}\"")
            {
                UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden,
            };
            Process? p;
            try { p = Process.Start(psi); }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223)
            { throw new InvalidOperationException("Hai risposto «No» alla richiesta di Windows. Non ho cambiato niente."); }
            if (p is null) throw new InvalidOperationException("L'helper non è partito.");
            p.WaitForExit();
            if (!File.Exists(outPath)) throw new InvalidOperationException($"L'helper si è chiuso senza risposta (codice {p.ExitCode}).");
            return JsonSerializer.Deserialize<List<WorkResult>>(File.ReadAllText(outPath)) ?? new();
        }
        finally
        {
            try { File.Delete(req); } catch { }
            try { File.Delete(outPath); } catch { }
        }
    }
}

