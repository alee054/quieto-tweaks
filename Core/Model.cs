namespace Quieto.Core;

public enum Risk { Basso, Medio, Alto }

public static class Categories
{
    public const string Prestazioni = "Prestazioni e giochi";
    public const string Rete = "Rete";
    public const string Debloat = "App e pubblicità";
    public const string Pulizia = "Pulizia";
    public const string Privacy = "Privacy";
    public const string Servizi = "Servizi in background";
    public const string Avanzate = "Avanzate (rischio alto)";
    public static readonly string[] All = { Prestazioni, Rete, Debloat, Pulizia, Privacy, Servizi, Avanzate };
}

/// <summary>Quello che una singola operazione vede nel sistema adesso.</summary>
public record OpReading(bool Available, bool IsDesired, string Current, string? Note = null);

/// <summary>
/// Una modifica elementare (un valore di registro, un'impostazione di alimentazione...).
/// Ogni operazione sa: leggere lo stato, salvare l'originale, applicare, rimettere l'originale.
/// </summary>
public abstract class Op
{
    /// <summary>Serve l'amministratore per scrivere?</summary>
    public abstract bool NeedsAdmin { get; }
    /// <summary>Descrizione tecnica breve, per "Dettagli".</summary>
    public abstract string Describe();
    public abstract OpReading Read();
    /// <summary>Salva l'originale (JSON) prima di cambiare.</summary>
    public abstract string Backup();
    public abstract void Apply();
    public abstract void Revert(string backup);
    /// <summary>Testo per la modalità prova: cosa cambierebbe.</summary>
    public virtual string PlanApply(OpReading r) => $"{Describe()}: ora «{r.Current}» → diventerebbe il valore consigliato";
    public virtual string PlanRevert(string backup) => $"{Describe()}: tornerebbe al valore salvato";
}

public sealed class Tweak
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }
    public required string Description { get; init; }
    public required Risk Risk { get; init; }
    public required Op[] Ops { get; init; }
    /// <summary>"", "riavvio", "disconnessione" ...</summary>
    public string After { get; init; } = "";
    /// <summary>Avviso mostrato prima di applicare (chiede conferma).</summary>
    public string? Warning { get; init; }
    public bool DesktopOnly { get; init; }
    public bool NeedsAdmin => Ops.Any(o => o.NeedsAdmin);
}

/// <summary>Azione una tantum (pulizia, riparazione rete). Non c'è niente da "annullare".</summary>
public sealed class ActionItem
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Category { get; init; }
    public required string Description { get; init; }
    public required Risk Risk { get; init; }
    public required bool NeedsAdmin { get; init; }
    /// <summary>Perché non si annulla (mostrato sul pulsante Annulla disattivato).</summary>
    public required string WhyNoUndo { get; init; }
    public string? Confirm { get; init; }
    /// <summary>Modalità prova: descrive cosa farebbe (sola lettura).</summary>
    public required Func<string> Plan { get; init; }
    /// <summary>Esegue davvero. Ritorna un riassunto.</summary>
    public required Func<string> Run { get; init; }
}

