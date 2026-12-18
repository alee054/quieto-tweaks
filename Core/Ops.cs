using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Quieto.Core;

// ---------------------------------------------------------------------------------------------
// Valore di registro
// ---------------------------------------------------------------------------------------------
public sealed class RegValueOp : Op
{
    readonly bool _machine;
    readonly string _path, _name;
    readonly RegistryValueKind _kind;
    readonly object _desired;

    /// <param name="hive">"HKCU" o "HKLM"</param>
    public RegValueOp(string hive, string path, string name, RegistryValueKind kind, object desired)
    {
        _machine = hive switch { "HKLM" => true, "HKCU" => false, _ => throw new ArgumentException(hive) };
        _path = path; _name = name; _kind = kind; _desired = desired;
    }

    public override bool NeedsAdmin => _machine;
    string Hive => _machine ? "HKLM" : "HKCU";
    public override string Describe() => $@"Registro {Hive}\{_path} → {_name}";

    RegistryKey Base() => RegistryKey.OpenBaseKey(_machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);

    static string Show(object? v, RegistryValueKind k) => v switch
    {
        null => "assente",
        byte[] b => Convert.ToHexString(b),
        string[] a => string.Join(";", a),
        int i when k == RegistryValueKind.DWord => ((uint)i).ToString(),
        _ => v.ToString() ?? "",
    };

    static bool Same(object? cur, object desired) => (cur, desired) switch
    {
        (null, _) => false,
        (byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b),
        (int a, int b) => a == b,
        (string a, string b) => a == b,
        _ => Equals(cur, desired),
    };

    public override OpReading Read()
    {
        using var b = Base();
        using var k = b.OpenSubKey(_path, false);
        var v = k?.GetValue(_name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        var kind = v is null ? RegistryValueKind.Unknown : k!.GetValueKind(_name);
        return new OpReading(true, Same(v, _desired), Show(v, kind));
    }

    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → {Show(_desired, _kind)}";

    public override string Backup()
    {
        using var b = Base();
        using var k = b.OpenSubKey(_path, false);
        var o = new JsonObject { ["keyExisted"] = k is not null };
        var v = k?.GetValue(_name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (v is null) { o["exists"] = false; return o.ToJsonString(); }
        var kind = k!.GetValueKind(_name);
        o["exists"] = true;
        o["kind"] = kind.ToString();
        o["data"] = v switch
        {
            byte[] bytes => JsonValue.Create(Convert.ToBase64String(bytes)),
            string[] arr => new JsonArray(arr.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray()),
            int i => JsonValue.Create(i),
            long l => JsonValue.Create(l),
            string s => JsonValue.Create(s),
            _ => throw new InvalidOperationException($"Tipo di valore non gestito in {_name}"),
        };
        return o.ToJsonString();
    }

    public override void Apply()
    {
        using var b = Base();
        using var k = b.CreateSubKey(_path, true) ?? throw new InvalidOperationException($"Non riesco ad aprire {Describe()}");
        k.SetValue(_name, _desired, _kind);
    }

    public override string PlanRevert(string backup)
    {
        var o = JsonNode.Parse(backup)!;
        return o["exists"]!.GetValue<bool>()
            ? $"{Describe()}: tornerebbe a {o["data"]!.ToJsonString()}"
            : $"{Describe()}: verrebbe cancellato (prima non c'era)";
    }

    public override void Revert(string backup)
    {
        var o = JsonNode.Parse(backup)!;
        using var b = Base();
        if (!o["exists"]!.GetValue<bool>())
        {
            using (var k = b.OpenSubKey(_path, true))
                k?.DeleteValue(_name, false);
            // Se la chiave l'avevamo creata noi ed è rimasta vuota, la togliamo.
            if (o["keyExisted"]?.GetValue<bool>() == false)
            {
                using var k2 = b.OpenSubKey(_path, false);
                if (k2 is not null && k2.ValueCount == 0 && k2.SubKeyCount == 0)
                {
                    k2.Dispose();
                    try { b.DeleteSubKey(_path, false); } catch { /* non importante */ }
                }
            }
            return;
        }
        var kind = Enum.Parse<RegistryValueKind>(o["kind"]!.GetValue<string>());
        var d = o["data"]!;
        object value = kind switch
        {
            RegistryValueKind.DWord => d.GetValue<int>(),
            RegistryValueKind.QWord => d.GetValue<long>(),
            RegistryValueKind.Binary => Convert.FromBase64String(d.GetValue<string>()),
            RegistryValueKind.MultiString => d.AsArray().Select(x => x!.GetValue<string>()).ToArray(),
            _ => d.GetValue<string>(),
        };
        using var kw = b.CreateSubKey(_path, true)!;
        kw.SetValue(_name, value, kind);
    }
}

// ---------------------------------------------------------------------------------------------
// Alimentazione (powercfg)
// ---------------------------------------------------------------------------------------------
public static class Power
{
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    static readonly Regex GuidRx = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
    static readonly Regex HexRx = new(@"0x([0-9a-fA-F]{8})");

    public static (string Guid, string Name) Active()
    {
        var r = Sys.Run(Sys.SysExe("powercfg.exe"), "/getactivescheme");
        var m = GuidRx.Match(r.Output);
        if (!m.Success) throw new InvalidOperationException("Non riesco a leggere il piano di alimentazione attivo.");
        var name = Regex.Match(r.Output, @"\((.+)\)\s*$").Groups[1].Value;
        return (m.Value.ToLowerInvariant(), name);
    }

    /// <summary>Valore "con alimentatore" (AC). Null se l'impostazione non esiste su questo PC.</summary>
    public static uint? ReadAc(string scheme, string sub, string setting)
    {
        var r = Sys.Run(Sys.SysExe("powercfg.exe"), $"/qh {scheme} {sub} {setting}");
        if (r.ExitCode != 0) return null;
        var hex = HexRx.Matches(r.Output);
        if (hex.Count < 2) return null;
        // Gli ultimi due numeri esadecimali dell'output sono: valore AC, valore DC.
        return Convert.ToUInt32(hex[^2].Groups[1].Value, 16);
    }

    public static void SetAc(string scheme, string sub, string setting, uint value)
    {
        var r = Sys.Run(Sys.SysExe("powercfg.exe"), $"/setacvalueindex {scheme} {sub} {setting} {value}");
        if (r.ExitCode != 0) throw new InvalidOperationException($"powercfg ha rifiutato la modifica: {r.Output}");
        if (scheme == Active().Guid) Sys.Run(Sys.SysExe("powercfg.exe"), $"/setactive {scheme}");
    }

    public static bool IsGuid(string s) => GuidRx.IsMatch(s) && s.Length == 36;
}

public sealed class PowerAcOp : Op
{
    readonly string _sub, _setting, _label;
    readonly uint _value;
    public PowerAcOp(string sub, string setting, uint value, string label)
    { _sub = sub; _setting = setting; _value = value; _label = label; }

    public override bool NeedsAdmin => true;
    public override string Describe() => $"Piano di alimentazione attivo → {_label} (con alimentatore)";

    public override OpReading Read()
    {
        var (scheme, _) = Power.Active();
        var v = Power.ReadAc(scheme, _sub, _setting);
        if (v is null) return new OpReading(false, false, "non disponibile", "Questo PC non ha questa impostazione.");
        return new OpReading(true, v == _value, v.Value.ToString());
    }
    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → {_value}";

    public override string Backup()
    {
        var (scheme, _) = Power.Active();
        var v = Power.ReadAc(scheme, _sub, _setting) ?? throw new InvalidOperationException("Impostazione di alimentazione non disponibile.");
        return new JsonObject { ["scheme"] = scheme, ["ac"] = v }.ToJsonString();
    }

    public override void Apply() => Power.SetAc(Power.Active().Guid, _sub, _setting, _value);

    public override string PlanRevert(string backup)
    {
        var o = JsonNode.Parse(backup)!;
        return $"{Describe()}: tornerebbe a {o["ac"]} (piano {o["scheme"]})";
    }

    public override void Revert(string backup)
    {
        var o = JsonNode.Parse(backup)!;
        var scheme = o["scheme"]!.GetValue<string>();
        if (!Power.IsGuid(scheme)) throw new InvalidOperationException("Copia di sicurezza non valida.");
        Power.SetAc(scheme, _sub, _setting, o["ac"]!.GetValue<uint>());
    }
}

public sealed class PowerPlanOp : Op
{
    public override bool NeedsAdmin => true;
    public override string Describe() => "Piano di alimentazione attivo → «Prestazioni elevate» di Windows";

    public override OpReading Read()
    {
        var (g, n) = Power.Active();
        return new OpReading(true, g == Power.HighPerformance, string.IsNullOrEmpty(n) ? g : n);
    }
    public override string PlanApply(OpReading r) => $"{Describe()}: ora «{r.Current}» → «Prestazioni elevate»";
    public override string Backup() => new JsonObject { ["scheme"] = Power.Active().Guid }.ToJsonString();

    public override void Apply()
    {
        var pc = Sys.SysExe("powercfg.exe");
        var r = Sys.Run(pc, $"/setactive {Power.HighPerformance}");
        if (r.ExitCode != 0)
        {
            // Su alcuni PC il piano è nascosto: lo ricreiamo dal modello di Windows con lo stesso GUID.
            Sys.Run(pc, $"-duplicatescheme {Power.HighPerformance} {Power.HighPerformance}");
            r = Sys.Run(pc, $"/setactive {Power.HighPerformance}");
            if (r.ExitCode != 0) throw new InvalidOperationException($"Non riesco ad attivare il piano: {r.Output}");
        }
    }

    public override string PlanRevert(string backup) => $"{Describe()}: tornerebbe al piano {JsonNode.Parse(backup)!["scheme"]}";

    public override void Revert(string backup)
    {
        var g = JsonNode.Parse(backup)!["scheme"]!.GetValue<string>();
        if (!Power.IsGuid(g)) throw new InvalidOperationException("Copia di sicurezza non valida.");
        var r = Sys.Run(Sys.SysExe("powercfg.exe"), $"/setactive {g}");
        if (r.ExitCode != 0) throw new InvalidOperationException($"Non riesco a rimettere il piano: {r.Output}");
    }
}

public sealed class HibernateOp : Op
{
    public override bool NeedsAdmin => true;
    public override string Describe() => "Ibernazione (powercfg /hibernate) e file hiberfil.sys";

    static bool IsOn()
    {
        using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var k = b.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Power");
        return k?.GetValue("HibernateEnabled") is int i && i != 0;
    }

    public override OpReading Read() { var on = IsOn(); return new OpReading(true, !on, on ? "attiva" : "spenta"); }
    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → spenta (hiberfil.sys cancellato)";
    public override string Backup() => new JsonObject { ["on"] = IsOn() }.ToJsonString();

    public override void Apply()
    {
        var r = Sys.Run(Sys.SysExe("powercfg.exe"), "/hibernate off");
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output);
    }

    public override string PlanRevert(string backup) =>
        JsonNode.Parse(backup)!["on"]!.GetValue<bool>() ? $"{Describe()}: verrebbe riaccesa" : $"{Describe()}: era già spenta, nessun cambio";

    public override void Revert(string backup)
    {
        if (!JsonNode.Parse(backup)!["on"]!.GetValue<bool>()) return;
        var r = Sys.Run(Sys.SysExe("powercfg.exe"), "/hibernate on");
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output);
    }
}

// ---------------------------------------------------------------------------------------------
// Attività pianificate
// ---------------------------------------------------------------------------------------------
public sealed class TasksOp : Op
{
    readonly string[] _paths;
    public TasksOp(params string[] paths) => _paths = paths;
    public override bool NeedsAdmin => true;
    public override string Describe() => "Attività pianificate: " + string.Join(", ", _paths.Select(p => p[(p.LastIndexOf('\\') + 1)..]));

    Dictionary<string, string> States()
    {
        var list = "@(" + string.Join(",", _paths.Select(Sys.PsQuote)) + ")";
        var script = $@"$r=@(); foreach($p in {list}){{ $i=$p.LastIndexOf('\'); $t=Get-ScheduledTask -TaskPath $p.Substring(0,$i+1) -TaskName $p.Substring($i+1) -ErrorAction SilentlyContinue;
$s='Missing'; if($t){{$s=[string]$t.State}}; $r+=[pscustomobject]@{{p=$p;s=$s}} }}; ConvertTo-Json -InputObject $r -Compress";
        var res = Sys.Ps(script);
        if (res.ExitCode != 0) throw new InvalidOperationException(res.Output);
        var arr = JsonNode.Parse(res.Output)!.AsArray();
        return arr.ToDictionary(x => x!["p"]!.GetValue<string>(), x => x!["s"]!.GetValue<string>());
    }

    public override OpReading Read()
    {
        var s = States();
        var present = s.Where(kv => kv.Value != "Missing").ToList();
        if (present.Count == 0) return new OpReading(false, false, "non presenti", "Queste attività non esistono su questo PC.");
        var off = present.Count(kv => kv.Value == "Disabled");
        return new OpReading(true, off == present.Count, $"{off} su {present.Count} disattivate");
    }
    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → tutte disattivate";

    public override string Backup() => JsonSerializer.Serialize(States());

    public override void Apply()
    {
        foreach (var (p, s) in States())
        {
            if (s is "Missing" or "Disabled") continue;
            var i = p.LastIndexOf('\\');
            var r = Sys.Ps($"Disable-ScheduledTask -TaskPath {Sys.PsQuote(p[..(i + 1)])} -TaskName {Sys.PsQuote(p[(i + 1)..])} | Out-Null");
            if (r.ExitCode != 0) throw new InvalidOperationException(r.Output);
        }
    }

    public override string PlanRevert(string backup) => $"{Describe()}: verrebbero riattivate quelle che erano attive";

    public override void Revert(string backup)
    {
        var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(backup) ?? new();
        foreach (var p in _paths) // usiamo solo i nostri percorsi, mai quelli letti dal file
        {
            if (!saved.TryGetValue(p, out var s) || s is "Missing" or "Disabled") continue;
            var i = p.LastIndexOf('\\');
            var r = Sys.Ps($"Enable-ScheduledTask -TaskPath {Sys.PsQuote(p[..(i + 1)])} -TaskName {Sys.PsQuote(p[(i + 1)..])} | Out-Null");
            if (r.ExitCode != 0) throw new InvalidOperationException(r.Output);
        }
    }
}

// ---------------------------------------------------------------------------------------------
// App di Windows (Appx)
// ---------------------------------------------------------------------------------------------
public static class AppxCache
{
    static Dictionary<string, (string Loc, string Family)>? _cache;
    static readonly object Lock = new();

    public static void Invalidate() { lock (Lock) _cache = null; }

    public static Dictionary<string, (string Loc, string Family)> Get()
    {
        lock (Lock)
        {
            if (_cache is not null) return _cache;
            var r = Sys.Ps("ConvertTo-Json -Compress -InputObject @(Get-AppxPackage | Select-Object Name,InstallLocation,PackageFamilyName)", 180_000);
            if (r.ExitCode != 0) throw new InvalidOperationException(r.Output);
            var d = new Dictionary<string, (string Loc, string Family)>(StringComparer.OrdinalIgnoreCase);
            foreach (var x in JsonNode.Parse(r.Output)!.AsArray())
                d[x!["Name"]!.GetValue<string>()] = (x["InstallLocation"]?.GetValue<string>() ?? "", x["PackageFamilyName"]?.GetValue<string>() ?? "");
            return _cache = d;
        }
    }
}

public sealed class AppxOp : Op
{
    readonly string _pkg, _label;
    public AppxOp(string pkg, string label) { _pkg = pkg; _label = label; }
    public override bool NeedsAdmin => false;
    public override string Describe() => $"App «{_label}» (pacchetto {_pkg}), solo per il tuo account";

    public override OpReading Read()
    {
        var installed = AppxCache.Get().ContainsKey(_pkg);
        return new OpReading(true, !installed, installed ? "installata" : "non installata");
    }
    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → rimossa";

    public override string Backup()
    {
        AppxCache.Get().TryGetValue(_pkg, out var info);
        return new JsonObject { ["location"] = info.Loc ?? "", ["family"] = info.Family ?? "" }.ToJsonString();
    }

    public override void Apply()
    {
        var r = Sys.Ps($"Get-AppxPackage -Name {Sys.PsQuote(_pkg)} | Remove-AppxPackage", 300_000);
        AppxCache.Invalidate();
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output);
    }

    public override string PlanRevert(string backup) => $"{Describe()}: verrebbe reinstallata dai file di Windows (se non ci sono più: dal Microsoft Store)";

    public override void Revert(string backup)
    {
        var j = JsonNode.Parse(backup)!;
        var loc = j["location"]?.GetValue<string>() ?? "";
        var family = j["family"]?.GetValue<string>() ?? "";
        var errors = new List<string>();
        // 1) Windows tiene una copia dell'app (preinstallata o già scaricata): la riattivo per il tuo account.
        if (family.Length > 0)
        {
            var r = Sys.Ps($"Add-AppxPackage -RegisterByFamilyName -MainPackage {Sys.PsQuote(family)}", 300_000);
            AppxCache.Invalidate();
            if (r.ExitCode == 0 && AppxCache.Get().ContainsKey(_pkg)) return;
            errors.Add(r.Output);
        }
        // 2) Altrimenti provo con il manifest della cartella dove era installata.
        var manifest = loc.Length == 0 ? "" : Path.Combine(loc, "AppxManifest.xml");
        if (manifest.Length > 0 && File.Exists(manifest))
        {
            var r = Sys.Ps($"Add-AppxPackage -DisableDevelopmentMode -Register {Sys.PsQuote(manifest)}", 300_000);
            AppxCache.Invalidate();
            if (r.ExitCode == 0 && AppxCache.Get().ContainsKey(_pkg)) return;
            errors.Add(r.Output);
        }
        var why = errors.Count > 0 ? " (" + errors[^1].Split('\n')[0].Trim() + ")" : "";
        throw new InvalidOperationException($"Non riesco a rimettere «{_label}» da solo{why}. Reinstallala dal Microsoft Store (cerca «{_label}»).");
    }
}

// ---------------------------------------------------------------------------------------------
// Risparmio energetico delle schede di rete via cavo
// ---------------------------------------------------------------------------------------------
public sealed class AdapterPowerOp : Op
{
    static readonly string[] Keywords = { "*EEE", "EEELinkAdvertisement", "AdvancedEEE", "EnableGreenEthernet", "GreenEthernet", "PowerSavingMode", "ULPMode" };
    public override bool NeedsAdmin => true;
    public override string Describe() => "Scheda di rete via cavo → risparmio energetico (EEE / Green Ethernet)";

    record Row(string a, string k, string v);

    static List<Row> Rows()
    {
        var kw = "@(" + string.Join(",", Keywords.Select(Sys.PsQuote)) + ")";
        var script = $@"$k={kw}; $r=@(Get-NetAdapter -Physical -ErrorAction SilentlyContinue | Where-Object {{ $_.MediaType -eq '802.3' }} | ForEach-Object {{ $a=$_.Name;
Get-NetAdapterAdvancedProperty -Name $a -AllProperties -ErrorAction SilentlyContinue | Where-Object {{ $k -contains $_.RegistryKeyword }} |
ForEach-Object {{ [pscustomobject]@{{a=$a;k=$_.RegistryKeyword;v=[string]($_.RegistryValue -join ',')}} }} }}); ConvertTo-Json -InputObject $r -Compress";
        var r = Sys.Ps(script);
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output);
        return JsonSerializer.Deserialize<List<Row>>(r.Output) ?? new();
    }

    public override OpReading Read()
    {
        var rows = Rows();
        if (rows.Count == 0) return new OpReading(false, false, "nessuna opzione", "Nessuna scheda via cavo con risparmio energetico regolabile.");
        var off = rows.Count(r => r.v == "0");
        return new OpReading(true, off == rows.Count, $"{off} su {rows.Count} opzioni già spente");
    }
    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → tutte spente (la rete si scollega per qualche secondo)";
    public override string Backup() => JsonSerializer.Serialize(Rows());

    static void Set(Row r)
    {
        if (!Keywords.Contains(r.k) || !Regex.IsMatch(r.v, @"^\d{1,5}$")) throw new InvalidOperationException("Copia di sicurezza non valida.");
        var res = Sys.Ps($"Set-NetAdapterAdvancedProperty -Name {Sys.PsQuote(r.a)} -RegistryKeyword {Sys.PsQuote(r.k)} -RegistryValue {Sys.PsQuote(r.v)}");
        if (res.ExitCode != 0) throw new InvalidOperationException(res.Output);
    }

    public override void Apply()
    {
        foreach (var r in Rows().Where(r => r.v != "0")) Set(r with { v = "0" });
    }

    public override string PlanRevert(string backup) => $"{Describe()}: tornerebbe ai valori salvati";

    public override void Revert(string backup)
    {
        var saved = JsonSerializer.Deserialize<List<Row>>(backup) ?? new();
        var now = Rows();
        foreach (var s in saved)
            if (now.Any(n => n.a == s.a && n.k == s.k && n.v != s.v)) Set(s);
    }
}

// ---------------------------------------------------------------------------------------------
// Servizi di Windows: da «Automatico» a «Manuale» (partono solo quando qualcuno li chiede)
// ---------------------------------------------------------------------------------------------
public sealed class ServiceManualOp : Op
{
    readonly string[] _names;
    public ServiceManualOp(params string[] names) => _names = names;
    public override bool NeedsAdmin => true;
    public override string Describe() => "Servizi " + string.Join(", ", _names) + " → avvio «Manuale»";

    /// <summary>Tipo di avvio letto dal registro: auto, delayed, demand, disabled, missing.</summary>
    static string StartOf(string name)
    {
        using var b = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var k = b.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + name);
        if (k?.GetValue("Start") is not int s) return "missing";
        return s switch
        {
            2 => k.GetValue("DelayedAutostart") is 1 ? "delayed-auto" : "auto",
            3 => "demand",
            4 => "disabled",
            _ => "other",
        };
    }

    static string Italian(string s) => s switch
    {
        "auto" => "automatico", "delayed-auto" => "automatico ritardato", "demand" => "manuale",
        "disabled" => "disattivato", "missing" => "non presente", _ => s,
    };

    Dictionary<string, string> States() => _names.ToDictionary(n => n, StartOf);

    public override OpReading Read()
    {
        var s = States().Where(kv => kv.Value != "missing").ToList();
        if (s.Count == 0) return new OpReading(false, false, "non presenti", "Questi servizi non esistono su questo PC.");
        var ok = s.Count(kv => kv.Value is "demand" or "disabled");
        return new OpReading(true, ok == s.Count, string.Join(", ", s.Select(kv => $"{kv.Key}: {Italian(kv.Value)}")));
    }
    public override string PlanApply(OpReading r) => $"{Describe()}: ora {r.Current} → quelli automatici diventerebbero manuali (effetto dal prossimo riavvio)";

    public override string Backup() => JsonSerializer.Serialize(States());

    static void Config(string name, string start)
    {
        var r = Sys.Run(Sys.SysExe("sc.exe"), $"config \"{name}\" start= {start}");
        if (r.ExitCode != 0) throw new InvalidOperationException($"{name}: {r.Output}");
    }

    public override void Apply()
    {
        foreach (var (n, s) in States())
            if (s is "auto" or "delayed-auto") Config(n, "demand");
    }

    public override string PlanRevert(string backup) => $"{Describe()}: tornerebbero come prima ({backup})";

    public override void Revert(string backup)
    {
        var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(backup) ?? new();
        foreach (var n in _names) // solo i nostri nomi, mai quelli letti dal file
        {
            if (!saved.TryGetValue(n, out var s) || s is not ("auto" or "delayed-auto" or "demand" or "disabled")) continue;
            if (StartOf(n) == "missing") continue;
            Config(n, s);
        }
    }
}

// ---------------------------------------------------------------------------------------------
// Impostazioni grafiche globali di DirectX (HKCU\Software\Microsoft\DirectX\UserGpuPreferences)
// Il valore "DirectXUserGlobalSettings" è una stringa "Chiave=Valore;Chiave=Valore;".
// Cambiamo una sola chiave e lasciamo le altre come sono. Annulla rimette la stringa intera.
// ---------------------------------------------------------------------------------------------
public sealed class DxGlobalOp : Op
{
    const string Path = @"Software\Microsoft\DirectX\UserGpuPreferences";
    const string Name = "DirectXUserGlobalSettings";
    readonly string _key, _value;
    readonly RegValueOp _whole;

    public DxGlobalOp(string key, string value)
    {
        _key = key; _value = value;
        _whole = new RegValueOp("HKCU", Path, Name, RegistryValueKind.String, "");
    }

    public override bool NeedsAdmin => false;
    public override string Describe() => $@"Registro HKCU\{Path} → {Name} ({_key})";

    static string? ReadRaw()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Path, false);
        return k?.GetValue(Name) as string;
    }

    static List<(string K, string V)> Parse(string? s) =>
        (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                 .Select(p => { var i = p.IndexOf('='); return i < 0 ? (p, "") : (p[..i], p[(i + 1)..]); })
                 .ToList();

    string? Current() => Parse(ReadRaw()).Where(p => p.K.Equals(_key, StringComparison.OrdinalIgnoreCase))
                                         .Select(p => p.V).Cast<string?>().LastOrDefault();

    public override OpReading Read()
    {
        var c = Current();
        return new OpReading(true, c == _value, c is null ? "non impostato (valore di Windows)" : $"{_key}={c}");
    }

    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → {_key}={_value}";

    public override string Backup() => _whole.Backup();

    public override void Apply()
    {
        var pairs = Parse(ReadRaw()).Where(p => !p.K.Equals(_key, StringComparison.OrdinalIgnoreCase)).ToList();
        pairs.Add((_key, _value));
        var text = string.Concat(pairs.Select(p => $"{p.K}={p.V};"));
        using var k = Registry.CurrentUser.CreateSubKey(Path, true)
            ?? throw new InvalidOperationException($"Non riesco ad aprire {Describe()}");
        k.SetValue(Name, text, RegistryValueKind.String);
    }

    public override string PlanRevert(string backup) => _whole.PlanRevert(backup);
    public override void Revert(string backup) => _whole.Revert(backup);
}
