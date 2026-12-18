using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using Quieto.Core;

namespace Quieto;

public abstract class Vm : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
    protected void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x5B, 0xD6, 0xB0));
    static readonly Brush Amber = new SolidColorBrush(Color.FromRgb(0xF2, 0xB7, 0x5B));
    static readonly Brush Grey = new SolidColorBrush(Color.FromRgb(0x8E, 0x9B, 0xAB));
    static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xF2, 0x6B, 0x6B));
    protected static Brush RiskBrush(Risk r) => r switch { Risk.Basso => Green, Risk.Medio => Amber, _ => Red };
    protected static Brush StatusBrush(StatusKind k) => k switch
    {
        StatusKind.Active => Green, StatusKind.Partial => Amber, _ => Grey,
    };
}

public sealed class TweakVm : Vm
{
    public Tweak T { get; }
    public TweakVm(Tweak t) => T = t;

    public string Name => T.Name;
    public string Icon => Glyphs.For(T.Category);
    public bool IsActive => Status.Kind == StatusKind.Active;
    public string Description => T.Description;
    public string RiskText => "Rischio " + T.Risk.ToString().ToLowerInvariant();
    public Brush RiskColor => RiskBrush(T.Risk);
    public string AdminText => T.NeedsAdmin ? "Serve amministratore" : "Solo il tuo account";
    public string AfterText => T.After.Length == 0 ? "Effetto subito" : "Dopo: " + T.After;

    TweakStatus _status = new(StatusKind.Unknown, "Lettura…", false, "");
    public TweakStatus Status { get => _status; set { Set(ref _status, value); Raise(nameof(StatusText)); Raise(nameof(StatusColor)); Raise(nameof(Detail)); Raise(nameof(CanApply)); Raise(nameof(IsActive)); } }

    bool _saved;
    /// <summary>Quieto ha salvato i valori originali: si può annullare.</summary>
    public bool Saved { get => _saved; set { Set(ref _saved, value); Raise(nameof(CanRevert)); Raise(nameof(StatusText)); } }

    bool _busy;
    public bool Busy { get => _busy; set { Set(ref _busy, value); Raise(nameof(CanApply)); Raise(nameof(CanRevert)); } }

    public string StatusText => "Stato attuale: " + Status.Text + (Saved ? "  ·  originale salvato da Quieto" : "");
    public Brush StatusColor => StatusBrush(Status.Kind);
    public string Detail => "Cosa cambia:\n" + (Status.Detail.Length > 0 ? Status.Detail : string.Join("\n", T.Ops.Select(o => "• " + o.Describe())));
    public bool CanApply => !Busy && Status.CanApply;
    public bool CanRevert => !Busy && Saved;
    public string RevertTip => Saved ? "Rimette i valori che c'erano prima" : "Niente da annullare: Quieto non ha cambiato questa impostazione";
}

public sealed class ActionVm : Vm
{
    public ActionItem A { get; }
    public ActionVm(ActionItem a) => A = a;

    public string Name => A.Name;
    public string Icon => "";
    public string Description => A.Description;
    public string RiskText => "Rischio " + A.Risk.ToString().ToLowerInvariant();
    public Brush RiskColor => RiskBrush(A.Risk);
    public string AdminText => A.NeedsAdmin ? "Serve amministratore" : "Solo il tuo account";
    public string AfterText => "Azione una tantum";
    public string RevertTip => "Non si annulla: " + A.WhyNoUndo;

    string _result = "Stato attuale: pronta";
    public string StatusText { get => _result; set => Set(ref _result, value); }

    bool _busy;
    public bool Busy { get => _busy; set { Set(ref _busy, value); Raise(nameof(CanRun)); } }
    public bool CanRun => !Busy;
}

/// <summary>Icone (Segoe Fluent Icons) per ogni sezione.</summary>
public static class Glyphs
{
    public const string Home = "", Log = "", Restore = "", Bios = "", Startup = "", Ram = "";
    public static string For(string category) => category switch
    {
        Categories.Prestazioni => "",
        Categories.Rete => "",
        Categories.Debloat => "",
        Categories.Pulizia => "",
        Categories.Privacy => "",
        Categories.Servizi => "",
        Categories.Avanzate => "\uE7BA",
        _ => "",
    };
}

/// <summary>Titolo di un gruppo nella Guida BIOS.</summary>
public sealed record BiosHeader(string Title);

/// <summary>Una scheda della Guida BIOS (sola lettura: niente pulsanti Applica/Annulla).</summary>
public sealed class BiosVm : Vm
{
    public BiosTip B { get; }
    public BiosVm(BiosTip b) { B = b; }
    public string Name => B.Name;
    public string What => B.What;
    public string Where => B.Where.Length == 0 ? "" : "Dove: " + B.Where;
    public string Value => B.Value.Length == 0 ? "" : "Valore consigliato: " + B.Value;
    public string Why => B.Why;
    public string RiskText => B.Group.Length == 0 ? "Sola lettura" : B.Group == BiosGuide.NonToccare ? "Da non toccare" : "Rischio " + B.Risk.ToString().ToLowerInvariant();
    public Brush RiskColor => RiskBrush(B.Group == BiosGuide.NonToccare ? Risk.Medio : B.Risk);
    string _state = "";
    public string State { get => _state; set { _state = value; Raise(nameof(State)); Raise(nameof(HasState)); } }
    public bool HasState => _state.Length > 0;
}



/// <summary>Una voce dell'avvio automatico.</summary>
public sealed class StartupVm : Vm
{
    public StartupItem S { get; private set; }
    public StartupVm(StartupItem s, string? original, string ram) { S = s; Original = original; Ram = ram; }
    public string Key => S.Key;
    public string Name => S.Name;
    public string Command => S.Command;
    public string Where => S.Where + (S.Machine ? " · serve amministratore" : "");
    public string Ram { get; }
    public bool HasRam => Ram.Length > 0;
    /// <summary>Valore originale salvato da Quieto (null = mai cambiata).</summary>
    public string? Original { get; }
    public bool Changed => Original is not null;
    public bool IsOn => S.Enabled;
    public string StateText => S.Protected ? "Protetta: Sicurezza di Windows" : S.Enabled ? "Parte con Windows" : "Spenta all'avvio";
    public Brush StateColor => S.Protected ? RiskBrush(Risk.Medio) : StatusBrush(S.Enabled ? StatusKind.Inactive : StatusKind.Active);
    public string ToggleText => S.Enabled ? "Spegni all'avvio" : "Riaccendi";
    bool _busy;
    public bool Busy { get => _busy; set { Set(ref _busy, value); Raise(nameof(CanToggle)); Raise(nameof(CanRestore)); } }
    public bool CanToggle => !Busy && !S.Protected;
    public bool CanRestore => !Busy && Changed;
}

/// <summary>Riepilogo in cima alla pagina RAM.</summary>
public sealed record RamSummary(string Title, string Text);

/// <summary>Un programma nella pagina «Cosa usa la RAM».</summary>
public sealed class ProcVm
{
    public ProgramUsage P { get; }
    readonly long _max;
    public ProcVm(ProgramUsage p, long max) { P = p; _max = Math.Max(1, max); }
    public string Name => P.Name;
    public string Size => P.Bytes >= 1L << 30 ? $"{P.Bytes / (double)(1L << 30):0.0} GB" : $"{P.Bytes / (1 << 20)} MB";
    public string Count => P.Processes == 1 ? "1 processo" : $"{P.Processes} processi";
    public double BarWidth => 4 + 290.0 * P.Bytes / _max;
    public string Tag => P.StartsWithWindows ? "Parte con Windows: puoi spegnerlo in «Avvio automatico»"
        : P.IsWindows ? "Parte di Windows" : "Programma aperto o servizio";
    public bool IsStartup => P.StartsWithWindows;
}


