using System.Text.Json;

namespace Quieto.Core;

/// <summary>
/// Esegue i lavori. Usato in due modi:
/// - dentro l'app, per i lavori del tuo account;
/// - come helper avviato con «Esegui come amministratore» (argomento --worker), per i lavori di sistema.
/// L'helper accetta solo ID presenti nel catalogo: non esegue mai comandi letti dal file.
/// </summary>
public static class Worker
{
    public static int RunFromFile(string requestPath)
    {
        var outPath = requestPath + ".out";
        try
        {
            if (!requestPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || !File.Exists(requestPath))
                return 2;
            var req = JsonSerializer.Deserialize<WorkRequest>(File.ReadAllText(requestPath))!;
            var results = RunTasks(req.Tasks);
            File.WriteAllText(outPath, JsonSerializer.Serialize(results));
            return 0;
        }
        catch (Exception e)
        {
            try { File.WriteAllText(outPath, JsonSerializer.Serialize(new[] { new WorkResult("error", "", false, e.Message) })); } catch { }
            return 3;
        }
    }

    public static List<WorkResult> RunTasks(List<WorkTask> tasks)
    {
        var results = new List<WorkResult>();
        foreach (var w in tasks)
        {
            try
            {
                switch (w.Kind)
                {
                    case Kinds.Restore:
                        results.Add(new(w.Kind, w.Id, true, CreateRestorePoint()));
                        break;
                    case Kinds.EnableRestore:
                        results.Add(new(w.Kind, w.Id, true, EnableRestore()));
                        break;
                    case Kinds.Apply:
                    {
                        var t = Catalog.Find(w.Id) ?? throw new InvalidOperationException("Tweak sconosciuto.");
                        if (t.DesktopOnly && Sys.HasBattery()) throw new InvalidOperationException("Questo tweak è solo per PC fissi.");
                        results.Add(new(w.Kind, w.Id, true, "", ApplyLocal(t)));
                        break;
                    }
                    case Kinds.Revert:
                    {
                        var t = Catalog.Find(w.Id) ?? throw new InvalidOperationException("Tweak sconosciuto.");
                        RevertLocal(t, w.Backups ?? new());
                        results.Add(new(w.Kind, w.Id, true, ""));
                        break;
                    }
                    case Kinds.Action:
                    {
                        var a = Actions.Find(w.Id) ?? throw new InvalidOperationException("Azione sconosciuta.");
                        results.Add(new(w.Kind, w.Id, true, a.Run()));
                        break;
                    }
                    case Kinds.StartupOff or Kinds.StartupOn:
                        // La chiave viene riletta dall'elenco reale: niente percorsi presi dal file.
                        results.Add(new(w.Kind, w.Id, true, "", new() { Startup.Set(w.Id, w.Kind == Kinds.StartupOn) }));
                        break;
                    case Kinds.StartupRestore:
                    {
                        var b = w.Backups is [var x, ..] ? x : throw new InvalidOperationException("Manca la copia del valore originale.");
                        if (b != "absent") Convert.FromBase64String(b); // controllo formato
                        Startup.Restore(w.Id, b);
                        results.Add(new(w.Kind, w.Id, true, ""));
                        break;
                    }
                    default:
                        throw new InvalidOperationException("Lavoro sconosciuto.");
                }
            }
            catch (Exception e)
            {
                results.Add(new(w.Kind, w.Id, false, e.Message));
                if (w.Kind == Kinds.Restore)
                {
                    // Senza punto di ripristino non si va avanti.
                    foreach (var rest in tasks.SkipWhile(x => x != w).Skip(1))
                        results.Add(new(rest.Kind, rest.Id, false, "Saltato: il punto di ripristino non è stato creato."));
                    break;
                }
            }
        }
        return results;
    }

    /// <summary>Salva l'originale di ogni operazione e applica. Se una fallisce, rimette a posto le precedenti.</summary>
    public static List<string> ApplyLocal(Tweak t)
    {
        var backups = new List<string>();
        try
        {
            foreach (var op in t.Ops)
            {
                var b = op.Backup();      // 1. salva il valore originale
                op.Apply();               // 2. cambia
                backups.Add(b);
            }
            return backups;
        }
        catch (Exception e)
        {
            var rollbackErrors = new List<string>();
            for (int i = backups.Count - 1; i >= 0; i--)
                try { t.Ops[i].Revert(backups[i]); } catch (Exception re) { rollbackErrors.Add(re.Message); }
            var msg = $"Non riuscito: {e.Message}. Le parti già cambiate sono state rimesse com'erano.";
            if (rollbackErrors.Count > 0) msg += " ATTENZIONE, non tutto è tornato a posto: " + string.Join("; ", rollbackErrors);
            throw new InvalidOperationException(msg);
        }
    }

    /// <summary>Rimette i valori salvati, dall'ultima operazione alla prima.</summary>
    public static void RevertLocal(Tweak t, List<string> backups)
    {
        if (backups.Count != t.Ops.Length) throw new InvalidOperationException("La copia di sicurezza non corrisponde a questo tweak.");
        var errors = new List<string>();
        for (int i = t.Ops.Length - 1; i >= 0; i--)
            try { t.Ops[i].Revert(backups[i]); } catch (Exception e) { errors.Add($"{t.Ops[i].Describe()}: {e.Message}"); }
        if (errors.Count > 0) throw new InvalidOperationException("Annullato solo in parte. " + string.Join(" | ", errors));
    }

    /// <summary>
    /// Crea un punto di ripristino e controlla che esista davvero.
    /// Windows ne permette uno ogni 24 ore: tolgo il limite per un attimo e poi rimetto il valore di prima.
    /// </summary>
    public static string CreateRestorePoint()
    {
        var desc = "Quieto - prima delle modifiche " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var script = $@"
$k='HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore'
$name='SystemRestorePointCreationFrequency'
$old=(Get-ItemProperty -Path $k -Name $name -ErrorAction SilentlyContinue).$name
$d={Sys.PsQuote(desc)}
try {{
  Set-ItemProperty -Path $k -Name $name -Value 0 -Type DWord
  Checkpoint-Computer -Description $d -RestorePointType MODIFY_SETTINGS
  $p=@(Get-ComputerRestorePoint | Where-Object {{ $_.Description -eq $d }})
  if($p.Count -eq 0){{ throw 'Windows non ha creato il punto di ripristino. La Protezione sistema potrebbe essere spenta sul disco C:.' }}
  'OK ' + $p[0].SequenceNumber
}} finally {{
  if($null -eq $old){{ Remove-ItemProperty -Path $k -Name $name -ErrorAction SilentlyContinue }}
  else {{ Set-ItemProperty -Path $k -Name $name -Value $old -Type DWord }}
}}";
        var r = Sys.Ps(script, 600_000);
        if (r.ExitCode != 0 || !r.Output.Contains("OK "))
            throw new InvalidOperationException("Punto di ripristino NON creato: " + Clean(r.Output) +
                " Puoi accendere la Protezione sistema dalla pagina «Ripristino».");
        return $"«{desc}» (numero {r.Output[(r.Output.LastIndexOf("OK ") + 3)..].Trim()})";
    }

    public static string EnableRestore()
    {
        var r = Sys.Ps(@"Enable-ComputerRestore -Drive 'C:\'; 'OK'");
        if (r.ExitCode != 0) throw new InvalidOperationException(Clean(r.Output));
        return "Protezione sistema accesa sul disco C:.";
    }

    static string Clean(string s)
    {
        var line = s.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith("+") && !l.StartsWith("At line")) ?? s;
        return line.Length > 300 ? line[..300] : line;
    }
}


