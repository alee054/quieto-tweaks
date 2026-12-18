using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Quieto.Core;

/// <summary>Un programma con tutti i suoi processi (sola lettura).</summary>
public sealed record ProgramUsage(string Name, string? Path, int Processes, long Bytes, bool IsWindows, bool StartsWithWindows);

/// <summary>Chi usa la RAM adesso. Solo lettura: Quieto non chiude mai processi.</summary>
public static class Memory
{
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    const uint QueryLimited = 0x1000;

    static string? PathOf(int pid)
    {
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024); int n = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    static readonly Dictionary<string, string> Friendly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["svchost"] = "Servizi di Windows (svchost)", ["MsMpEng"] = "Microsoft Defender", ["explorer"] = "Esplora file e desktop",
        ["dwm"] = "Gestione finestre di Windows (dwm)", ["System"] = "Sistema", ["Memory Compression"] = "Compressione memoria di Windows",
        ["msedgewebview2"] = "Componenti web di Edge (WebView2)", ["SearchHost"] = "Ricerca di Windows", ["StartMenuExperienceHost"] = "Menu Start",
    };

    public static (List<ProgramUsage> Programs, int TotalProcesses) Snapshot()
    {
        var startupExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var startupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var s in Startup.List())
            {
                if (Startup.ExePath(s.Command) is { } p) startupExes.Add(System.IO.Path.GetFileName(p));
                startupNames.Add(s.Name);
            }
        }
        catch { /* l'elenco di avvio è solo un aiuto in più */ }

        var groups = new Dictionary<string, (string Name, string? Path, int Count, long Bytes, bool Win)>(StringComparer.OrdinalIgnoreCase);
        var all = Process.GetProcesses();
        foreach (var p in all)
        {
            try
            {
                if (p.Id is 0) continue;
                var path = PathOf(p.Id);
                string name;
                if (Friendly.TryGetValue(p.ProcessName, out var f)) name = f;
                else
                {
                    string? desc = null;
                    if (path is not null) try { desc = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); } catch { }
                    name = string.IsNullOrWhiteSpace(desc) ? p.ProcessName : desc!;
                }
                bool win = path is null || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase);
                var key = name;
                groups.TryGetValue(key, out var g);
                groups[key] = (name, g.Path ?? path, g.Count + 1, g.Bytes + p.WorkingSet64, g.Count == 0 ? win : g.Win && win);
            }
            catch { /* processo chiuso nel frattempo */ }
            finally { p.Dispose(); }
        }

        var list = groups.Values
            .Select(g => new ProgramUsage(g.Name, g.Path, g.Count, g.Bytes, g.Win,
                (g.Path is not null && startupExes.Contains(System.IO.Path.GetFileName(g.Path))) || startupNames.Contains(g.Name)))
            .OrderByDescending(x => x.Bytes).ToList();
        return (list, all.Length);
    }
}
