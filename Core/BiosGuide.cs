using System.Management;

namespace Quieto.Core;

/// <summary>
/// Guida BIOS di SOLA LETTURA. Quieto non cambia mai il BIOS: qui spiega cosa conviene impostare a mano.
/// Testi scritti per Quieto, pensati per schede AM4 (Ryzen 5000). I percorsi dei menu sono quelli tipici
/// dei BIOS ASUS: possono cambiare un po' da una versione all'altra.
/// </summary>
public sealed record BiosTip(string Group, string Name, string What, string Where, string Value, Risk Risk, string Why)
{
    public Func<string>? Detect { get; init; }
}

public static class BiosGuide
{
    public const string Consigliate = "Consigliate";
    public const string Facoltative = "Facoltative (preferenze)";
    public const string Lascia = "Lascia come sono (EXM le cambia, io no)";
    public const string NonToccare = "Non toccare";

    public static readonly string[] Groups = { Consigliate, Facoltative, Lascia, NonToccare };

    public static string Intro()
    {
        var board = Wmi("Win32_BaseBoard", "Manufacturer", "Product");
        var bios = Wmi("Win32_BIOS", "SMBIOSBIOSVersion");
        return $"Il tuo PC: {board}, BIOS versione {bios}.\n" +
               "Quieto non tocca il BIOS: questa pagina spiega solo cosa puoi cambiare tu, a mano.\n" +
               "Per entrare nel BIOS: riavvia e premi più volte Canc (Del). Sulle schede ASUS premi F7 per la «Advanced Mode».\n" +
               "Per tornare indietro su tutto: nel BIOS premi F5 («Load Optimized Defaults») e poi F10 per salvare. " +
               "Attenzione: F5 rimette di fabbrica anche il profilo della RAM.";
    }

    public static readonly BiosTip[] All =
    {
        new(Consigliate, "Profilo della RAM (D.O.C.P.)",
            "Fa andare la RAM alla velocità scritta sulla confezione. Senza profilo, molte RAM restano più lente.",
            "Ai Tweaker › Ai Overclock Tuner › D.O.C.P.", "D.O.C.P. (il profilo della tua RAM)", Risk.Basso,
            "È un profilo previsto dal produttore della RAM. Se il PC non si avvia, il BIOS di solito torna da solo ai valori sicuri.")
            { Detect = RamProfile },

        new(Consigliate, "Curva delle ventole (Q-Fan)",
            "Decide quanto girano le ventole in base alla temperatura. Una curva fatta bene tiene il PC fresco e silenzioso.",
            "Monitor › Q-Fan Configuration (oppure tasto F6: «Q-Fan Control»)", "Profilo «Standard» o curva tua", Risk.Basso,
            "Non abbassare troppo la ventola della CPU: controlla le temperature dopo."),

        new(Consigliate, "Aggiorna il BIOS",
            "Gli aggiornamenti correggono errori, migliorano la stabilità della RAM e la sicurezza.",
            "Tool › ASUS EZ Flash 3 Utility (file preso dal sito ASUS, sezione supporto della tua scheda)", "Ultima versione stabile", Risk.Medio,
            "Non spegnere mai il PC durante l'aggiornamento. Dopo, le impostazioni tornano di fabbrica: rimetti il D.O.C.P.")
            { Detect = () => $"Ora hai la versione {Wmi("Win32_BIOS", "SMBIOSBIOSVersion")} del {BiosDate()}. Controlla sul sito ASUS se ce n'è una più recente." },

        new(Facoltative, "Resizable BAR",
            "Permette alla CPU di vedere tutta la memoria della scheda video. In alcuni giochi dà qualche FPS in più.",
            "Advanced › PCI Subsystem Settings › Above 4G Decoding = Enabled, poi Re-Size BAR Support = Auto", "Enabled / Auto", Risk.Basso,
            "Serve una scheda video che lo supporti e Windows avviato in modalità UEFI (CSM spento).")
            { Detect = ReBar },

        new(Facoltative, "Bluetooth e Wi-Fi integrati",
            "Se usi solo il cavo di rete e niente Bluetooth, puoi spegnerli. Liberi un po' di risorse e niente altro.",
            "Advanced › Onboard Devices Configuration", "Disabled (solo se non li usi)", Risk.Basso,
            "Cuffie, controller e mouse Bluetooth smettono di funzionare finché non li riaccendi."),

        new(Facoltative, "Accensione dalla rete (Wake on LAN)",
            "Impedisce che il PC si accenda da solo per un pacchetto di rete.",
            "Advanced › APM Configuration › Power On By PCI-E", "Disabled", Risk.Basso,
            "Se usi l'accensione a distanza, lascialo acceso."),

        new(Facoltative, "ErP Ready",
            "Riduce il consumo a PC spento.",
            "Advanced › APM Configuration › ErP Ready", "Enable (S4+S5)", Risk.Basso,
            "Da spento le porte USB non ricaricano più il telefono e i LED restano spenti. Disattiva anche Wake on LAN."),

        new(Lascia, "Global C-State Control",
            "Gli stati di riposo della CPU. EXM consiglia di spegnerli per avere meno latenza.",
            "Advanced › AMD CBS › Global C-state Control", "Auto (non toccare)", Risk.Medio,
            "Sui Ryzen 5000 spegnerli alza consumi e calore e può ridurre il boost sui singoli core. Il guadagno nei giochi di solito non si misura."),

        new(Lascia, "Power Supply Idle Control",
            "Come si comporta la CPU quando il PC è quasi fermo.",
            "Advanced › AMD CBS › CPU Common Options › Power Supply Idle Control", "Auto", Risk.Basso,
            "Mettilo su «Typical Current Idle» solo se il PC si blocca o si riavvia quando non fai niente."),

        new(Lascia, "Risparmio energetico PCIe (ASPM)",
            "Fa riposare i collegamenti PCIe quando non lavorano. EXM lo spegne.",
            "Advanced › Onboard Devices Configuration / AMD PBS (il nome cambia)", "Auto", Risk.Basso,
            "Su un PC fisso la differenza è minima. Spegnerlo aumenta solo i consumi."),

        new(Lascia, "Gear Down Mode, BankGroupSwap, Power Down Mode",
            "Opzioni avanzate della RAM. EXM le cambia per ridurre la latenza.",
            "Ai Tweaker › DRAM Timing Control", "Auto", Risk.Medio,
            "Servono solo se fai overclock della RAM e poi provi la stabilità per ore. Sbagliate danno blocchi e schermate blu."),

        new(Lascia, "Memory Context Restore",
            "Salta l'allenamento della RAM a ogni avvio, così il PC parte prima.",
            "Advanced › AMD CBS › UMC Common Options › DDR4 Common Options", "Auto", Risk.Medio,
            "Su alcune RAM causa instabilità. Se il PC è stabile e parte in tempi normali, lascialo così."),

        new(Lascia, "Spread Spectrum",
            "Fa «oscillare» di poco la frequenza dei clock per ridurre i disturbi elettrici. EXM lo spegne.",
            "Ai Tweaker (voci «Spread Spectrum»)", "Auto", Risk.Basso,
            "Spegnerlo serve solo per overclock estremi. Non porta FPS in più."),

        new(NonToccare, "Protezioni contro il surriscaldamento",
            "PROCHOT, Thermal Monitor, limiti di corrente e simili: fanno rallentare la CPU quando è troppo calda.",
            "AMD CBS e Ai Tweaker (molte non sono nemmeno visibili)", "Lasciare accese", Risk.Medio,
            "EXM ha voci per spegnerle. Senza queste protezioni rischi di danneggiare CPU o scheda madre."),

        new(NonToccare, "Segnalazione degli errori hardware",
            "AER, ECC, errori PCIe: avvisano quando la RAM o un dispositivo sbaglia.",
            "AMD CBS / PCI Subsystem Settings", "Lasciare come sono", Risk.Medio,
            "Spegnerle non dà prestazioni: nasconde solo i problemi."),

        new(NonToccare, "SVM Mode e IOMMU",
            "SVM è la virtualizzazione dei Ryzen (serve a VirtualBox). IOMMU protegge la memoria dai dispositivi.",
            "Advanced › CPU Configuration › SVM Mode;  Advanced › AMD CBS › NBIO Common Options › IOMMU", "Lasciare come sono", Risk.Medio,
            "Spegnendo SVM le macchine virtuali smettono di funzionare. IOMMU fa parte della tua regola «niente protezioni spente»."),

        new(NonToccare, "fTPM e Secure Boot",
            "Servono a Windows 11 e a BitLocker.",
            "Advanced › AMD fTPM configuration;  Boot › Secure Boot", "Lasciare accesi", Risk.Medio,
            "Spegnendo il TPM con BitLocker attivo, al riavvio ti chiede la chiave di ripristino."),
    };

    // ------------------------------------------------------------------ letture (solo lettura, via WMI)
    static string RamProfile()
    {
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Speed, ConfiguredClockSpeed, PartNumber FROM Win32_PhysicalMemory");
            var mods = s.Get().Cast<ManagementObject>().Select(m => (
                Rated: Convert.ToInt32(m["Speed"] ?? 0), Now: Convert.ToInt32(m["ConfiguredClockSpeed"] ?? 0),
                Part: (m["PartNumber"]?.ToString() ?? "").Trim())).ToList();
            if (mods.Count == 0) return "Non riesco a leggere la RAM da Windows.";
            var m0 = mods[0];
            if (m0.Rated > 0 && m0.Now >= m0.Rated)
                return $"Già a posto: la RAM ({mods.Count} moduli {m0.Part}) va a {m0.Now} MT/s, la sua velocità.";
            return $"Da controllare: la RAM va a {m0.Now} MT/s ma è fatta per {m0.Rated} MT/s. Probabilmente il D.O.C.P. è spento.";
        }
        catch (Exception e) { return "Non riesco a leggere la RAM: " + e.Message; }
    }

    static string ReBar()
    {
        var gpu = Wmi("Win32_VideoController", "Name");
        if (gpu.Contains("RTX 20", StringComparison.OrdinalIgnoreCase) || gpu.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            return $"La tua scheda video ({gpu}) non supporta Resizable BAR: non serve attivarlo.";
        return $"Scheda video: {gpu}. Controlla sul sito del produttore se supporta Resizable BAR.";
    }

    static string BiosDate()
    {
        try
        {
            using var s = new ManagementObjectSearcher("SELECT ReleaseDate FROM Win32_BIOS");
            var raw = s.Get().Cast<ManagementObject>().First()["ReleaseDate"]?.ToString() ?? "";
            return ManagementDateTimeConverter.ToDateTime(raw).ToString("dd/MM/yyyy");
        }
        catch { return "data sconosciuta"; }
    }

    static string Wmi(string cls, params string[] props)
    {
        try
        {
            using var s = new ManagementObjectSearcher($"SELECT {string.Join(",", props)} FROM {cls}");
            var vals = s.Get().Cast<ManagementObject>()
                .Select(m => string.Join(" ", props.Select(p => m[p]?.ToString()?.Trim()).Where(v => !string.IsNullOrEmpty(v))))
                .Where(v => v.Length > 0 && !v.Contains("Virtual Display", StringComparison.OrdinalIgnoreCase));
            return string.Join(", ", vals) is { Length: > 0 } r ? r : "sconosciuto";
        }
        catch { return "sconosciuto"; }
    }
}
