using Microsoft.Win32;

namespace Quieto.Core;

/// <summary>
/// Programmi che partono con Windows. Quieto li accende o spegne con lo stesso interruttore
/// usato da Gestione attività (chiavi «StartupApproved»): il programma e la sua voce
/// di avvio restano dove sono, quindi si torna indietro sempre.
/// </summary>
public sealed record StartupItem(
    string Key,          // es. "U|Run|Discord"
    string Name,         // nome della voce
    string Command,      // comando o collegamento
    bool Machine,        // true = per tutti gli utenti (serve amministratore)
    string ApprovedPath, // sottochiave StartupApproved
    bool Enabled,
    bool Protected)      // voci di sicurezza di Windows: non si toccano
{
    public string Where => Machine ? "Per tutti gli utenti" : "Solo il tuo account";
}

public static class Startup
{
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Run32Key = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Voci che non spegniamo mai (icona e avvisi di Sicurezza di Windows).</summary>
    static readonly string[] ProtectedNames = { "SecurityHealth", "WindowsDefender", "Windows Defender" };

    static RegistryKey Hive(bool machine) =>
        RegistryKey.OpenBaseKey(machine ? RegistryHive.LocalMachine : RegistryHive.CurrentUser, RegistryView.Registry64);

    /// <summary>Elenca le voci (sola lettura).</summary>
    public static List<StartupItem> List()
    {
        var list = new List<StartupItem>();

        void FromRun(bool machine, string runPath, string approvedSub, string tag)
        {
            using var h = Hive(machine);
            using var k = h.OpenSubKey(runPath);
            if (k is null) return;
            foreach (var n in k.GetValueNames())
            {
                if (n.Length == 0) continue;
                var cmd = k.GetValue(n)?.ToString() ?? "";
                list.Add(Make($"{(machine ? "M" : "U")}|{tag}|{n}", n, cmd, machine, approvedSub));
            }
        }

        void FromFolder(bool machine, string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var f in Directory.GetFiles(folder))
            {
                var file = Path.GetFileName(f);
                if (file.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(Make($"{(machine ? "M" : "U")}|Folder|{file}", Path.GetFileNameWithoutExtension(file), f, machine, "StartupFolder"));
            }
        }

        FromRun(false, RunKey, "Run", "Run");
        FromRun(true, RunKey, "Run", "Run");
        FromRun(true, Run32Key, "Run32", "Run32");
        FromFolder(false, Environment.GetFolderPath(Environment.SpecialFolder.Startup));
        FromFolder(true, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup));
        return list.OrderBy(i => i.Protected).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static StartupItem Make(string key, string name, string cmd, bool machine, string approvedSub)
    {
        var path = Approved + approvedSub;
        var valueName = ValueName(key);
        bool enabled = true;
        using (var h = Hive(machine))
        using (var k = h.OpenSubKey(path))
            if (k?.GetValue(valueName) is byte[] b && b.Length > 0)
                enabled = (b[0] & 1) == 0; // 02/06 = acceso, 03/07 = spento
        bool prot = ProtectedNames.Any(p => name.Equals(p, StringComparison.OrdinalIgnoreCase));
        return new StartupItem(key, name, cmd, machine, path, enabled, prot);
    }

    /// <summary>Nome del valore in StartupApproved: è il nome della voce (o del file, per le cartelle).</summary>
    static string ValueName(string key) => key[(key.IndexOf('|', 2) + 1)..];

    public static StartupItem? Find(string key) => List().FirstOrDefault(i => i.Key == key);

    /// <summary>Valore attuale in StartupApproved, in Base64 ("absent" se non c'è). È la copia di sicurezza.</summary>
    public static string ReadRaw(StartupItem it)
    {
        using var h = Hive(it.Machine);
        using var k = h.OpenSubKey(it.ApprovedPath);
        return k?.GetValue(ValueName(it.Key)) is byte[] b ? Convert.ToBase64String(b) : "absent";
    }

    /// <summary>Accende o spegne. Ritorna la copia di sicurezza del valore di prima.</summary>
    public static string Set(string key, bool on)
    {
        var it = Find(key) ?? throw new InvalidOperationException("Questa voce di avvio non esiste più.");
        if (it.Protected) throw new InvalidOperationException("Questa voce fa parte della Sicurezza di Windows: Quieto non la tocca.");
        var backup = ReadRaw(it);
        var data = new byte[12];
        data[0] = on ? (byte)2 : (byte)3;
        if (!on) BitConverter.GetBytes(DateTime.Now.ToFileTime()).CopyTo(data, 4);
        using var h = Hive(it.Machine);
        using var k = h.CreateSubKey(it.ApprovedPath, true) ?? throw new InvalidOperationException("Non riesco ad aprire " + it.ApprovedPath);
        k.SetValue(ValueName(key), data, RegistryValueKind.Binary);
        return backup;
    }

    /// <summary>Rimette esattamente il valore salvato.</summary>
    public static void Restore(string key, string backup)
    {
        var it = Find(key) ?? throw new InvalidOperationException("Questa voce di avvio non esiste più (il programma è stato disinstallato?).");
        using var h = Hive(it.Machine);
        using var k = h.CreateSubKey(it.ApprovedPath, true) ?? throw new InvalidOperationException("Non riesco ad aprire " + it.ApprovedPath);
        if (backup == "absent") k.DeleteValue(ValueName(key), false);
        else k.SetValue(ValueName(key), Convert.FromBase64String(backup), RegistryValueKind.Binary);
    }

    /// <summary>Percorso del programma dentro il comando (per collegarlo ai processi in esecuzione).</summary>
    public static string? ExePath(string command)
    {
        var c = Environment.ExpandEnvironmentVariables(command.Trim());
        if (c.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        if (c.StartsWith('"')) { var e = c.IndexOf('"', 1); return e > 1 ? c[1..e] : null; }
        var i = c.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? c[..(i + 4)] : null;
    }
}
