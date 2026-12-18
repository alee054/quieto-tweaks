using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Quieto.Core;

// ---------------------------------------------------------------------------------------------
// Lo stesso valore di registro in tante chiavi che esistono già (dispositivi, logger…).
// Non crea chiavi nuove: tocca solo quelle trovate. Salva l'originale di ognuna.
// ---------------------------------------------------------------------------------------------
public sealed class MultiRegOp : Op
{
    readonly string _label, _name;
    readonly RegistryValueKind _kind;
    readonly object _desired;
    readonly Func<List<string>> _targets;   // percorsi completi sotto HKLM

    public MultiRegOp(string label, Func<List<string>> targets, string name, RegistryValueKind kind, object desired)
    { _label = label; _targets = targets; _name = name; _kind = kind; _desired = desired; }

    public override bool NeedsAdmin => true;
    public override string Describe() => $"{_label} → {_name}";

    static RegistryKey Lm() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    static bool Same(object? cur, object desired) => (cur, desired) switch
    {
        (byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b),
        (int a, int b) => a == b,
        _ => false,
    };

    public override OpReading Read()
    {
        var t = _targets();
        if (t.Count == 0) return new OpReading(false, false, "nessuna chiave", "Niente da cambiare su questo PC.");
        using var b = Lm();
        int ok = t.Count(p => { using var k = b.OpenSubKey(p, false); return Same(k?.GetValue(_name), _desired); });
        return new OpReading(true, ok == t.Count, $"{ok} su {t.Count} già impostati");
    }

    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → tutti impostati";

    public override string Backup()
    {
        using var b = Lm();
        var arr = new JsonArray();
        foreach (var p in _targets())
        {
            using var k = b.OpenSubKey(p, false);
            var v = k?.GetValue(_name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            var o = new JsonObject { ["path"] = p, ["exists"] = v is not null };
            if (v is not null)
            {
                o["kind"] = k!.GetValueKind(_name).ToString();
                o["data"] = v switch
                {
                    byte[] bytes => JsonValue.Create(Convert.ToBase64String(bytes)),
                    int i => JsonValue.Create(i),
                    long l => JsonValue.Create(l),
                    string s => JsonValue.Create(s),
                    _ => throw new InvalidOperationException($"Tipo di valore non gestito in {p}\\{_name}"),
                };
            }
            arr.Add(o);
        }
        return arr.ToJsonString();
    }

    public override void Apply()
    {
        using var b = Lm();
        foreach (var p in _targets())
        {
            using var k = b.OpenSubKey(p, true) ?? throw new InvalidOperationException($"Non riesco ad aprire HKLM\\{p}");
            k.SetValue(_name, _desired, _kind);
        }
    }

    public override string PlanRevert(string backup) =>
        $"{Describe()}: {JsonNode.Parse(backup)!.AsArray().Count} chiavi tornerebbero come prima";

    public override void Revert(string backup)
    {
        using var b = Lm();
        foreach (var o in JsonNode.Parse(backup)!.AsArray())
        {
            var p = o!["path"]!.GetValue<string>();
            using var k = b.OpenSubKey(p, true);
            if (k is null) continue;   // il dispositivo non c'è più
            if (!o["exists"]!.GetValue<bool>()) { k.DeleteValue(_name, false); continue; }
            var kind = Enum.Parse<RegistryValueKind>(o["kind"]!.GetValue<string>());
            var d = o["data"]!;
            object v = kind switch
            {
                RegistryValueKind.DWord => d.GetValue<int>(),
                RegistryValueKind.QWord => d.GetValue<long>(),
                RegistryValueKind.Binary => Convert.FromBase64String(d.GetValue<string>()),
                _ => d.GetValue<string>(),
            };
            k.SetValue(_name, v, kind);
        }
    }
}

/// <summary>Trova le chiavi su cui lavorano i MultiRegOp.</summary>
public static class RegTargets
{
    const string Class = @"SYSTEM\CurrentControlSet\Control\Class\";
    public const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";
    public const string MediaClass = "{4d36e96c-e325-11ce-bfc1-08002be10318}";

    static RegistryKey Lm() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    /// <summary>Le istanze (0000, 0001…) di una classe di dispositivi, facoltativamente filtrate per produttore.</summary>
    public static List<string> ClassInstances(string classGuid, string? provider = null, string? sub = null)
    {
        var res = new List<string>();
        using var b = Lm();
        using var c = b.OpenSubKey(Class + classGuid, false);
        if (c is null) return res;
        foreach (var n in c.GetSubKeyNames().Where(n => Regex.IsMatch(n, @"^\d{4}$")))
        {
            using var k = c.OpenSubKey(n, false);
            if (k is null) continue;
            if (provider is not null &&
                !((k.GetValue("ProviderName") as string ?? "") + " " + (k.GetValue("DriverDesc") as string ?? ""))
                    .Contains(provider, StringComparison.OrdinalIgnoreCase)) continue;
            var path = Class + classGuid + "\\" + n + (sub is null ? "" : "\\" + sub);
            using var s = b.OpenSubKey(path, false);
            if (s is not null) res.Add(path);
        }
        return res;
    }

    /// <summary>Le «Device Parameters» dei dispositivi USB collegati, che hanno già il valore indicato.</summary>
    public static List<string> UsbDeviceParams(string valueName)
    {
        var res = new List<string>();
        using var b = Lm();
        using var usb = b.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB", false);
        if (usb is null) return res;
        foreach (var dev in usb.GetSubKeyNames())
        {
            using var d = usb.OpenSubKey(dev, false);
            if (d is null) continue;
            foreach (var inst in d.GetSubKeyNames())
            {
                var path = $@"SYSTEM\CurrentControlSet\Enum\USB\{dev}\{inst}\Device Parameters";
                try
                {
                    using var k = b.OpenSubKey(path, false);
                    if (k?.GetValue(valueName) is not null) res.Add(path);
                }
                catch { /* chiave protetta: la saltiamo */ }
            }
        }
        return res;
    }

    /// <summary>I logger automatici di Windows (Autologger) che esistono e che gli amministratori possono cambiare.</summary>
    public static List<string> Autologgers(params string[] names)
    {
        using var b = Lm();
        return names.Select(n => @"SYSTEM\CurrentControlSet\Control\WMI\Autologger\" + n)
            .Where(p => { using var k = b.OpenSubKey(p, false); return k is not null && AdminsCanWrite(k); }).ToList();
    }

    /// <summary>Alcune chiavi sono protette da Windows (solo SYSTEM le può cambiare): quelle le lasciamo stare.</summary>
    static bool AdminsCanWrite(RegistryKey k)
    {
        try
        {
            var admins = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null);
            var rules = k.GetAccessControl().GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier));
            bool allow = false;
            foreach (System.Security.AccessControl.RegistryAccessRule r in rules)
            {
                if (!r.IdentityReference.Equals(admins) || (r.RegistryRights & System.Security.AccessControl.RegistryRights.SetValue) == 0) continue;
                if (r.AccessControlType == System.Security.AccessControl.AccessControlType.Deny) return false;
                allow = true;
            }
            return allow;
        }
        catch { return false; }
    }
}

// ---------------------------------------------------------------------------------------------
// Protezioni di Windows per tutto il sistema (Set-ProcessMitigation -System).
// Copia di sicurezza: i due valori di registro dove Windows le salva.
// ---------------------------------------------------------------------------------------------
public sealed class MitigationOp : Op
{
    const string Kernel = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
    static readonly Regex Name = new(@"^[A-Za-z0-9]+$");
    readonly string _group, _prop, _disable, _label;
    readonly RegValueOp _opt = new("HKLM", Kernel, "MitigationOptions", RegistryValueKind.Binary, Array.Empty<byte>());
    readonly RegValueOp _audit = new("HKLM", Kernel, "MitigationAuditOptions", RegistryValueKind.Binary, Array.Empty<byte>());

    /// <param name="group">gruppo in Get-ProcessMitigation, es. DynamicCode</param>
    /// <param name="prop">proprietà nel gruppo, es. BlockDynamicCode</param>
    /// <param name="disable">nome per Set-ProcessMitigation -Disable</param>
    public MitigationOp(string group, string prop, string disable, string label)
    {
        if (!Name.IsMatch(group) || !Name.IsMatch(prop) || !Name.IsMatch(disable)) throw new ArgumentException(label);
        _group = group; _prop = prop; _disable = disable; _label = label;
    }

    public override bool NeedsAdmin => true;
    public override string Describe() => $"Protezione di sistema «{_label}» (Set-ProcessMitigation -System)";

    string Current()
    {
        var r = Sys.Ps($"[string](Get-ProcessMitigation -System).{_group}.{_prop}");
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output.Trim());
        return r.Output.Trim().ToUpperInvariant();
    }

    static string Show(string s) => s switch { "ON" => "accesa", "OFF" => "spenta", "NOTSET" => "valore di Windows", _ => s };

    public override OpReading Read()
    {
        var c = Current();
        return new OpReading(true, c == "OFF", Show(c));
    }
    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → spenta";

    public override string Backup() =>
        new JsonObject { ["opt"] = JsonNode.Parse(_opt.Backup()), ["audit"] = JsonNode.Parse(_audit.Backup()) }.ToJsonString();

    public override void Apply()
    {
        var r = Sys.Ps($"Set-ProcessMitigation -System -Disable {_disable}");
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output.Trim());
    }

    public override string PlanRevert(string backup) => $"{Describe()}: tornerebbe com'era (dopo il riavvio)";

    public override void Revert(string backup)
    {
        var o = JsonNode.Parse(backup)!;
        _opt.Revert(o["opt"]!.ToJsonString());
        _audit.Revert(o["audit"]!.ToJsonString());
    }
}

// ---------------------------------------------------------------------------------------------
// Protezioni TCP: «Memory Pressure Protection» e profili (netsh int tcp ... security)
// ---------------------------------------------------------------------------------------------
public sealed class TcpSecurityOp : Op
{
    public override bool NeedsAdmin => true;
    public override string Describe() => "Protezioni TCP (netsh int tcp set security: mpp e profiles)";

    static (string Mpp, string Profiles) Now()
    {
        var r = Sys.Run(Sys.SysExe("netsh.exe"), "int tcp show security");
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output.Trim());
        var vals = Regex.Matches(r.Output, @":\s*(enabled|disabled)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value.ToLowerInvariant()).ToList();
        if (vals.Count < 2) throw new InvalidOperationException("Non riesco a leggere lo stato delle protezioni TCP.");
        return (vals[0], vals[1]);
    }

    public override OpReading Read()
    {
        var (m, p) = Now();
        return new OpReading(true, m == "disabled" && p == "disabled", $"mpp {m}, profili {p}");
    }
    public override string PlanApply(OpReading r) => $"{Describe()}: {r.Current} → entrambe disabled";

    public override string Backup()
    {
        var (m, p) = Now();
        return new JsonObject { ["mpp"] = m, ["profiles"] = p }.ToJsonString();
    }

    static void Set(string m, string p)
    {
        if (!Regex.IsMatch(m + p, "^(enabled|disabled)(enabled|disabled)$")) throw new InvalidOperationException("Copia di sicurezza non valida.");
        var r = Sys.Run(Sys.SysExe("netsh.exe"), $"int tcp set security mpp={m} profiles={p}");
        if (r.ExitCode != 0) throw new InvalidOperationException(r.Output.Trim());
    }

    public override void Apply() => Set("disabled", "disabled");
    public override string PlanRevert(string backup) => $"{Describe()}: tornerebbe a {backup}";
    public override void Revert(string backup)
    {
        var o = JsonNode.Parse(backup)!;
        Set(o["mpp"]!.GetValue<string>(), o["profiles"]!.GetValue<string>());
    }
}
