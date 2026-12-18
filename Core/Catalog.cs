using Microsoft.Win32;
using static Quieto.Core.Categories;

namespace Quieto.Core;

/// <summary>
/// Tutti i tweak approvati in Fase 2. Testi scritti da zero.
/// Regola: un tweak "admin" contiene solo modifiche di sistema (HKLM, powercfg, servizi, attività);
/// un tweak "utente" solo modifiche del tuo account (HKCU, app). Così l'helper con permessi
/// di amministratore non tocca mai le impostazioni personali.
/// </summary>
public static class Catalog
{
    const RegistryValueKind DW = RegistryValueKind.DWord;
    const RegistryValueKind SZ = RegistryValueKind.String;
    const RegistryValueKind BIN = RegistryValueKind.Binary;

    const string AdvWarning = "Questo spegne una protezione di sicurezza di Windows. Il guadagno di velocità è quasi nullo e il PC diventa più esposto a programmi dannosi. Vuoi continuare lo stesso?";
    static Tweak Adv(string id, string name, string desc, params Op[] ops) => new()
    { Id = id, Category = Avanzate, Risk = Risk.Alto, After = "riavvio", Name = name, Description = desc, Warning = AdvWarning, Ops = ops };

    static RegValueOp Cu(string path, string name, int v) => new("HKCU", path, name, DW, v);
    static RegValueOp CuS(string path, string name, string v) => new("HKCU", path, name, SZ, v);
    static RegValueOp Lm(string path, string name, int v) => new("HKLM", path, name, DW, v);

    const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    const string ExplAdv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    const string SubProc = "54533251-82be-4824-96c1-47b60b740d00";

    public static readonly Tweak[] Tweaks = BuildTweaks();
    public static Tweak? Find(string id) => Tweaks.FirstOrDefault(t => t.Id == id);

    static Tweak[] BuildTweaks()
    {
        var list = new List<Tweak>
        {
            // ----------------------------------------------------------------- Prestazioni e giochi
            new() { Id = "perf.gamecapture", Category = Prestazioni, Risk = Risk.Basso,
                Name = "Niente registrazione dei giochi in background",
                Description = "Spegne la cattura automatica dei giochi di Windows. Il gioco non registra più in sottofondo.",
                Ops = new Op[] { Cu(@"System\GameConfigStore", "GameDVR_Enabled", 0),
                                 Cu(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0) } },

            new() { Id = "perf.hags", Category = Prestazioni, Risk = Risk.Basso, After = "riavvio",
                Name = "Pianificazione GPU con accelerazione hardware",
                Description = "La scheda video gestisce da sola la sua coda di lavoro. È la stessa opzione di Impostazioni › Schermo › Grafica. Serve una GPU recente.",
                Ops = new Op[] { Lm(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2) } },

            new() { Id = "perf.windowedgames", Category = Prestazioni, Risk = Risk.Basso, After = "riavvio del gioco",
                Name = "Ottimizzazioni per giochi in finestra",
                Description = "I giochi DirectX 10 e 11 in finestra o senza bordi usano il modo di disegno moderno. Meno ritardo, come a schermo intero. È la stessa opzione di Impostazioni › Schermo › Grafica.",
                Ops = new Op[] { new DxGlobalOp("SwapEffectUpgradeEnable", "1") } },

            new() { Id = "perf.visual", Category = Prestazioni, Risk = Risk.Basso, After = "disconnessione",
                Name = "Effetti visivi leggeri",
                Description = "Toglie animazioni e ombre di finestre e menu. Windows sembra più scattante sui PC lenti.",
                Ops = new Op[] {
                    Cu(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2),
                    new RegValueOp("HKCU", @"Control Panel\Desktop", "UserPreferencesMask", RegistryValueKind.Binary,
                                   new byte[] { 0x90, 0x12, 0x03, 0x80, 0x10, 0x00, 0x00, 0x00 }),
                    CuS(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0"),
                    Cu(ExplAdv, "TaskbarAnimations", 0) } },

            new() { Id = "perf.transparency", Category = Prestazioni, Risk = Risk.Basso,
                Name = "Niente trasparenze",
                Description = "Barra delle applicazioni e menu diventano a tinta unita.",
                Ops = new Op[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0) } },

            new() { Id = "perf.mouse", Category = Prestazioni, Risk = Risk.Basso, After = "disconnessione",
                Name = "Mouse senza accelerazione",
                Description = "Il puntatore si muove sempre della stessa distanza, a qualsiasi velocità. Utile per mirare nei giochi.",
                Ops = new Op[] { CuS(@"Control Panel\Mouse", "MouseSpeed", "0"),
                                 CuS(@"Control Panel\Mouse", "MouseThreshold1", "0"),
                                 CuS(@"Control Panel\Mouse", "MouseThreshold2", "0") } },

            new() { Id = "perf.keyboard", Category = Prestazioni, Risk = Risk.Basso, After = "disconnessione",
                Name = "Tastiera più reattiva",
                Description = "Quando tieni premuto un tasto, la ripetizione parte prima ed è al massimo della velocità.",
                Ops = new Op[] { CuS(@"Control Panel\Keyboard", "KeyboardDelay", "0"),
                                 CuS(@"Control Panel\Keyboard", "KeyboardSpeed", "31") } },

            new() { Id = "perf.startupdelay", Category = Prestazioni, Risk = Risk.Basso, After = "riavvio",
                Name = "Avvio app senza attesa",
                Description = "Le app di avvio partono subito dopo l'accesso, senza i secondi di attesa di Windows.",
                Ops = new Op[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0) } },

            new() { Id = "perf.notifications", Category = Prestazioni, Risk = Risk.Basso, After = "disconnessione",
                Name = "Niente notifiche a comparsa",
                Description = "Spegne i fumetti di notifica di app e sistema. Le notifiche importanti di sicurezza restano.",
                Ops = new Op[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\PushNotifications", "ToastEnabled", 0) } },

            new() { Id = "perf.powerplan", Category = Prestazioni, Risk = Risk.Basso,
                Name = "Piano energetico «Prestazioni elevate»",
                Description = "Usa il piano di Windows pensato per la massima velocità. Consuma un po' di più.",
                Ops = new Op[] { new PowerPlanOp() } },

            new() { Id = "perf.cpu", Category = Prestazioni, Risk = Risk.Medio, DesktopOnly = true,
                Name = "Processore sempre pronto (solo PC fisso)",
                Description = "Con l'alimentatore collegato, la CPU non scende sotto il 100% e non 'parcheggia' i core. Più calore e consumo.",
                Warning = "Il processore resterà sempre alla massima velocità quando il PC è acceso. Scalderà e consumerà di più. Continuare?",
                Ops = new Op[] { new PowerAcOp(SubProc, "893dee8e-2bef-41e0-89c6-b55d0929964c", 100, "stato minimo del processore %"),
                                 new PowerAcOp(SubProc, "0cc5b647-c1df-4637-891a-dec35c318583", 100, "core sempre attivi %") } },

            new() { Id = "perf.usbsuspend", Category = Prestazioni, Risk = Risk.Basso,
                Name = "Porte USB sempre attive",
                Description = "Con l'alimentatore collegato, Windows non mette in pausa le porte USB. Meno scollegamenti di mouse, tastiera e cuffie.",
                Ops = new Op[] { new PowerAcOp("2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0, "sospensione selettiva USB") } },

            new() { Id = "perf.sleep", Category = Prestazioni, Risk = Risk.Basso,
                Name = "Niente sospensione automatica",
                Description = "Con l'alimentatore collegato, il PC non va in sospensione da solo. Puoi sempre sospenderlo a mano.",
                Ops = new Op[] { new PowerAcOp("238c9fa8-0aad-41ed-83f4-97be242c8f20", "29f6c1db-86da-48c5-9fdb-f2b67b1f44da", 0, "minuti prima della sospensione (0 = mai)") } },

            new() { Id = "perf.hibernate", Category = Prestazioni, Risk = Risk.Basso,
                Name = "Spegni ibernazione",
                Description = "Cancella il file di ibernazione e libera alcuni GB. Perdi l'«avvio rapido» di Windows.",
                Ops = new Op[] { new HibernateOp() } },

            // ----------------------------------------------------------------- Nuovi in 1.2 (ispirati ai tweak "premium" di EXM, scritti da zero)
            new() { Id = "perf.pcieaspm", Category = Prestazioni, Risk = Risk.Basso,
                Name = "Scheda video sempre collegata al massimo",
                Description = "Con l'alimentatore collegato, il collegamento PCIe della scheda video non va in risparmio energetico. Evita piccoli ritardi quando la GPU si «risveglia».",
                Ops = new Op[] { new PowerAcOp("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, "risparmio energetico PCIe") } },

            new() { Id = "perf.vsyncidle", Category = Prestazioni, Risk = Risk.Basso, After = "riavvio",
                Name = "Niente pausa del sincronismo video",
                Description = "Mette a 0 il tempo dopo cui Windows mette in pausa il sincronismo dello schermo. Impostazione non documentata: l'effetto, se c'è, è piccolo.",
                Ops = new Op[] { Lm(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers\Scheduler", "VsyncIdleTimeout", 0) } },

            new() { Id = "perf.nvpstate", Category = Prestazioni, Risk = Risk.Medio, After = "riavvio",
                Name = "NVIDIA: frequenza sempre alta",
                Description = "La scheda NVIDIA non scende ai clock bassi quando è poco usata. Frametime più regolari, ma consuma e scalda di più anche sul desktop.",
                Warning = "La scheda video resterà sempre ai clock alti: più consumo, più calore e ventole più rumorose anche quando non giochi. Vuoi continuare?",
                Ops = new Op[] { new MultiRegOp("Driver della scheda NVIDIA", () => RegTargets.ClassInstances(RegTargets.DisplayClass, "NVIDIA"), "DisableDynamicPstate", DW, 1) } },

            new() { Id = "perf.nvpcilatency", Category = Prestazioni, Risk = Risk.Basso, After = "riavvio",
                Name = "NVIDIA: latenza PCI standard",
                Description = "Imposta il vecchio «timer di latenza PCI» del driver NVIDIA a 32. È un'impostazione storica: sulle schede moderne spesso non cambia niente.",
                Ops = new Op[] { new MultiRegOp("Driver della scheda NVIDIA", () => RegTargets.ClassInstances(RegTargets.DisplayClass, "NVIDIA"), "PciLatencyTimerControl", DW, 0x20) } },

            new() { Id = "perf.audioidle", Category = Prestazioni, Risk = Risk.Medio, After = "riavvio",
                Name = "Audio sempre sveglio",
                Description = "Le schede audio non vanno in riposo dopo qualche secondo di silenzio. Niente «click» o primo suono tagliato. Consuma un po' di più.",
                Ops = new Op[] {
                    new MultiRegOp("Dispositivi audio (PowerSettings)", () => RegTargets.ClassInstances(RegTargets.MediaClass, null, "PowerSettings"), "ConservationIdleTime", BIN, new byte[4]),
                    new MultiRegOp("Dispositivi audio (PowerSettings)", () => RegTargets.ClassInstances(RegTargets.MediaClass, null, "PowerSettings"), "PerformanceIdleTime", BIN, new byte[4]),
                    new MultiRegOp("Dispositivi audio (PowerSettings)", () => RegTargets.ClassInstances(RegTargets.MediaClass, null, "PowerSettings"), "IdlePowerState", BIN, new byte[4]) } },

            new() { Id = "perf.usbdevices", Category = Prestazioni, Risk = Risk.Basso, After = "riavvio o ricollega i dispositivi",
                Name = "Mouse, tastiera e controller USB sempre pronti",
                Description = "Spegne il risparmio energetico dentro i singoli dispositivi USB collegati. Meno ritardi al primo movimento dopo una pausa.",
                Ops = new Op[] {
                    new MultiRegOp("Dispositivi USB", () => RegTargets.UsbDeviceParams("EnhancedPowerManagementEnabled"), "EnhancedPowerManagementEnabled", DW, 0),
                    new MultiRegOp("Dispositivi USB", () => RegTargets.UsbDeviceParams("AllowIdleIrpInD3"), "AllowIdleIrpInD3", DW, 0) } },

            new() { Id = "net.wifipower", Category = Rete, Risk = Risk.Basso,
                Name = "Wi-Fi senza risparmio energetico",
                Description = "Con l'alimentatore collegato, la scheda Wi-Fi resta alla massima potenza. Ping più stabile, meno cali di connessione.",
                Ops = new Op[] { new PowerAcOp("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, "risparmio energetico Wi-Fi") } },

            new() { Id = "priv.autologgers", Category = Privacy, Risk = Risk.Basso, After = "riavvio",
                Name = "Spegni i registri automatici di telemetria",
                Description = "Ferma i «logger» che Windows avvia a ogni accensione per raccogliere dati di diagnostica e telemetria. I registri eventi normali restano.",
                Ops = new Op[] { new MultiRegOp("Logger automatici di telemetria", () => RegTargets.Autologgers(
                    "AutoLogger-Diagtrack-Listener", "Diagtrack-Listener", "SQMLogger", "Cellcore", "CloudExperienceHostOobe",
                    "WiFiSession", "RadioMgr", "LwtNetLog", "Mellanox-Kernel", "ReFSLog"), "Start", DW, 0) } },

            new() { Id = "priv.energy", Category = Privacy, Risk = Risk.Basso, After = "riavvio",
                Name = "Niente stima dei consumi per app",
                Description = "Windows smette di calcolare in sottofondo quanta energia usa ogni app. Su un PC fisso quei dati non servono.",
                Ops = new Op[] {
                    Lm(@"SYSTEM\CurrentControlSet\Control\Power", "EnergyEstimationEnabled", 0),
                    Lm(@"SYSTEM\CurrentControlSet\Control\Power\EnergyEstimation\TaggedEnergy", "DisableTaggedEnergyLogging", 1),
                    Lm(@"SYSTEM\CurrentControlSet\Control\Power\EnergyEstimation\TaggedEnergy", "TelemetryMaxApplication", 0),
                    Lm(@"SYSTEM\CurrentControlSet\Control\Power\EnergyEstimation\TaggedEnergy", "TelemetryMaxTagPerApplication", 0) } },

            new() { Id = "clean.storagesense", Category = Pulizia, Risk = Risk.Basso,
                Name = "Sensore memoria spento",
                Description = "Windows non cancella più da solo file temporanei e cestino in sottofondo. La pulizia la decidi tu.",
                Ops = new Op[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy", "01", 0) } },

            new() { Id = "svc.driversearch", Category = Servizi, Risk = Risk.Medio,
                Name = "Windows non cerca driver da solo",
                Description = "Windows Update non cambia più i driver per conto suo. Utile se un aggiornamento automatico ti sostituisce il driver NVIDIA.",
                Warning = "Da ora i driver (per esempio NVIDIA) li aggiorni tu, con l'app del produttore. Windows Update resta acceso per tutto il resto. Vuoi continuare?",
                Ops = new Op[] { Lm(@"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching", "SearchOrderConfig", 0) } },

            // ----------------------------------------------------------------- Avanzate: spengono protezioni di sicurezza
            Adv("adv.dyncode", "Consenti il codice dinamico",
                "Spegne per tutto il sistema il blocco del codice generato al volo. Di solito su Windows è già spento: qui viene forzato a spento.",
                new MitigationOp("DynamicCode", "BlockDynamicCode", "BlockDynamicCode", "blocco del codice dinamico")),
            Adv("adv.extpoint", "Consenti i punti di estensione",
                "Spegne il blocco delle DLL di estensione (hook, IME…) caricate nei programmi.",
                new MitigationOp("ExtensionPoint", "DisableExtensionPoints", "DisableExtensionPoints", "blocco dei punti di estensione")),
            Adv("adv.fonts", "Consenti i font non di sistema",
                "Spegne il blocco dei font caricati da fuori dalla cartella Fonts di Windows.",
                new MitigationOp("FontDisable", "DisableNonSystemFonts", "DisableNonSystemFonts", "blocco dei font non di sistema")),
            Adv("adv.strict", "Spegni il controllo rigoroso degli handle",
                "Windows non chiude più subito un programma che usa un handle non valido.",
                new MitigationOp("StrictHandle", "Enable", "StrictHandle", "controllo rigoroso degli handle")),
            Adv("adv.win32k", "Consenti le chiamate Win32k",
                "Spegne il blocco delle chiamate di sistema grafiche Win32k.",
                new MitigationOp("SystemCall", "DisableWin32kSystemCalls", "DisableWin32kSystemCalls", "blocco chiamate Win32k")),
            Adv("adv.sehop", "Spegni SEHOP",
                "Spegne la protezione della catena delle eccezioni (SEHOP) per tutti i programmi. Riguarda soprattutto i programmi a 32 bit.",
                Lm(@"SYSTEM\CurrentControlSet\Control\Session Manager\kernel", "DisableExceptionChainValidation", 1)),
            Adv("adv.tcpsec", "Spegni le protezioni TCP",
                "Spegne la «Memory Pressure Protection» e i profili di sicurezza TCP. Servono contro alcuni attacchi di rete che riempiono la memoria.",
                new TcpSecurityOp()),

            // ----------------------------------------------------------------- Rete
            new() { Id = "net.deliveryopt", Category = Rete, Risk = Risk.Basso,
                Name = "Non condividere gli aggiornamenti con altri PC",
                Description = "Windows scarica gli aggiornamenti solo da Microsoft e non li invia ad altri PC. Gli aggiornamenti restano attivi.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0) } },

            new() { Id = "net.routing", Category = Rete, Risk = Risk.Basso, After = "riavvio",
                Name = "Rete più protetta da reindirizzamenti",
                Description = "Ignora i pacchetti che provano a cambiare il percorso della tua connessione (ICMP redirect e source routing).",
                Ops = new Op[] { Lm(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "EnableICMPRedirect", 0),
                                 Lm(@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "DisableIPSourceRouting", 2),
                                 Lm(@"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters", "DisableIPSourceRouting", 2) } },

            new() { Id = "net.adapterpower", Category = Rete, Risk = Risk.Medio,
                Name = "Rete via cavo senza risparmio energetico",
                Description = "Spegne «Energy Efficient Ethernet» e opzioni simili della scheda di rete via cavo. Il Wi-Fi non viene toccato.",
                Warning = "La connessione via cavo si interromperà per qualche secondo. Continuare?",
                Ops = new Op[] { new AdapterPowerOp() } },

            // ----------------------------------------------------------------- App e pubblicità
            new() { Id = "app.copilot", Category = Debloat, Risk = Risk.Basso, After = "riavvio",
                Name = "Spegni Copilot di Windows",
                Description = "Attiva la regola di sistema che disattiva Copilot nella barra delle applicazioni.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1) } },

            new() { Id = "app.ai", Category = Debloat, Risk = Risk.Basso, After = "riavvio",
                Name = "Spegni Recall e Click to Do",
                Description = "Windows non salva istantanee dello schermo per l'IA e non propone azioni sul contenuto.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                                 Lm(@"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableClickToDo", 1) } },

            new() { Id = "app.cocreator", Category = Debloat, Risk = Risk.Basso,
                Name = "Spegni l'IA in Paint",
                Description = "Disattiva Cocreator e la generazione di immagini in Paint.",
                Ops = new Op[] { Lm(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint", "DisableCocreator", 1) } },

            // «Spegni il pannello Widget» tolto: su Windows 11 26H2 il driver di protezione UCPD blocca la scrittura
            // sia della policy (HKLM\...\Dsh) sia di TaskbarDa (verificato nella VM di prova). Non lo aggiro.

            new() { Id = "app.chat", Category = Debloat, Risk = Risk.Basso,
                Name = "Togli il pulsante Chat",
                Description = "Nasconde il pulsante Chat (Teams) dalla barra delle applicazioni.",
                Ops = new Op[] { Cu(ExplAdv, "TaskbarMn", 0) } },

            new() { Id = "app.silentinstall", Category = Debloat, Risk = Risk.Basso,
                Name = "Niente app installate da sole",
                Description = "Windows smette di installare app suggerite e di mostrarle nel menu Start.",
                Ops = new Op[] { Cu(Cdm, "SilentInstalledAppsEnabled", 0), Cu(Cdm, "PreInstalledAppsEnabled", 0),
                                 Cu(Cdm, "OemPreInstalledAppsEnabled", 0), Cu(Cdm, "SystemPaneSuggestionsEnabled", 0),
                                 Cu(Cdm, "SubscribedContent-338388Enabled", 0) } },

            new() { Id = "app.background", Category = Debloat, Risk = Risk.Medio,
                Name = "App dello Store ferme in background",
                Description = "Le app dello Store non lavorano quando sono chiuse. Alcune potrebbero non mandarti notifiche.",
                Ops = new Op[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1) } },

            new() { Id = "app.tasks", Category = Debloat, Risk = Risk.Basso,
                Name = "Spegni le attività di raccolta dati",
                Description = "Disattiva 4 attività pianificate che raccolgono dati di compatibilità e utilizzo.",
                Ops = new Op[] { new TasksOp(
                    @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
                    @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
                    @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
                    @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip") } },

            new() { Id = "app.chrome", Category = Debloat, Risk = Risk.Basso,
                Name = "Chrome più leggero e riservato",
                Description = "Chrome non invia statistiche d'uso e non resta aperto in background. Chrome scriverà «gestito dalla tua organizzazione»: è normale.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Google\Chrome", "MetricsReportingEnabled", 0),
                                 Lm(@"SOFTWARE\Policies\Google\Chrome", "BackgroundModeEnabled", 0) } },

            new() { Id = "app.edge", Category = Debloat, Risk = Risk.Basso,
                Name = "Edge più leggero e riservato",
                Description = "Edge manda il minimo dei dati diagnostici e nasconde la barra laterale. Edge continua ad aggiornarsi normalmente.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Microsoft\Edge", "DiagnosticData", 0),
                                 Lm(@"SOFTWARE\Policies\Microsoft\Edge", "HubsSidebarEnabled", 0) } },

            // ----------------------------------------------------------------- Privacy
            new() { Id = "priv.telemetry", Category = Privacy, Risk = Risk.Medio, After = "riavvio",
                Name = "Dati diagnostici al minimo",
                Description = "Windows invia solo i dati obbligatori e spegne il servizio di telemetria. Hub di Feedback e Insider non funzioneranno.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0),
                                 Lm(@"SYSTEM\CurrentControlSet\Services\DiagTrack", "Start", 4) } },

            new() { Id = "priv.adid", Category = Privacy, Risk = Risk.Basso,
                Name = "Niente ID pubblicitario",
                Description = "Le app non possono usare un codice unico per mostrarti pubblicità mirata.",
                Ops = new Op[] { Cu(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0) } },

            new() { Id = "priv.ads", Category = Privacy, Risk = Risk.Basso,
                Name = "Niente consigli e pubblicità di Windows",
                Description = "Toglie suggerimenti, «Lo sapevi che» e pubblicità da Start, Impostazioni, schermata di blocco ed Esplora file.",
                Ops = new Op[] { Cu(Cdm, "SubscribedContent-310093Enabled", 0), Cu(Cdm, "SubscribedContent-338389Enabled", 0),
                                 Cu(Cdm, "SubscribedContent-353694Enabled", 0), Cu(Cdm, "SubscribedContent-353696Enabled", 0),
                                 Cu(Cdm, "SoftLandingEnabled", 0), Cu(Cdm, "RotatingLockScreenOverlayEnabled", 0),
                                 Cu(ExplAdv, "ShowSyncProviderNotifications", 0) } },

            new() { Id = "priv.activity", Category = Privacy, Risk = Risk.Basso,
                Name = "Niente cronologia attività",
                Description = "Windows non registra e non invia l'elenco di cosa fai sul PC.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0),
                                 Lm(@"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0) } },

            new() { Id = "priv.inking", Category = Privacy, Risk = Risk.Basso,
                Name = "Niente raccolta di scrittura e digitazione",
                Description = "Windows non impara da quello che scrivi a mano o con la tastiera.",
                Ops = new Op[] { Cu(@"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1),
                                 Cu(@"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1),
                                 Cu(@"Software\Microsoft\InputPersonalization\TrainedDataStore", "HarvestContacts", 0) } },

            new() { Id = "priv.speech", Category = Privacy, Risk = Risk.Basso,
                Name = "Riconoscimento vocale solo sul PC",
                Description = "La voce non viene inviata a Microsoft per essere riconosciuta online.",
                Ops = new Op[] { Cu(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0) } },

            new() { Id = "priv.feedback", Category = Privacy, Risk = Risk.Basso,
                Name = "Niente richieste di feedback",
                Description = "Windows non ti chiede più di dare un voto o un parere.",
                Ops = new Op[] { Cu(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0) } },

            new() { Id = "priv.werr", Category = Privacy, Risk = Risk.Basso,
                Name = "Non inviare i rapporti di errore",
                Description = "Quando un'app si blocca, Windows non invia il rapporto a Microsoft.",
                Ops = new Op[] { Lm(@"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1) } },

            new() { Id = "priv.websearch", Category = Privacy, Risk = Risk.Basso, After = "riavvio",
                Name = "Ricerca di Windows senza risultati web",
                Description = "La ricerca del menu Start cerca solo sul PC, non su Bing.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1) } },

            new() { Id = "priv.remoteassist", Category = Privacy, Risk = Risk.Basso,
                Name = "Spegni Assistenza remota",
                Description = "Nessuno può chiederti di prendere il controllo del PC con Assistenza remota. Desktop remoto non viene toccato.",
                Ops = new Op[] { Lm(@"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0) } },

            new() { Id = "priv.ceip", Category = Privacy, Risk = Risk.Basso,
                Name = "Spegni il programma esperienza utente",
                Description = "Programma vecchio e quasi dismesso. Effetto piccolo, nessun rischio.",
                Ops = new Op[] { Lm(@"SOFTWARE\Policies\Microsoft\SQMClient\Windows", "CEIPEnable", 0) } },
        };

        // App preinstallate da togliere (solo per il tuo account).
        (string pkg, string label)[] apps =
        {
            ("Microsoft.BingNews", "Notizie / Microsoft Start"), ("Microsoft.BingWeather", "Meteo"),
            ("Microsoft.BingFinance", "MSN Money"), ("Microsoft.BingSports", "MSN Sport"), ("Microsoft.BingTravel", "MSN Viaggi"),
            ("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection"), ("Microsoft.MicrosoftMahjong", "Mahjong"),
            ("Microsoft.MicrosoftMinesweeper", "Prato fiorito"), ("Clipchamp.Clipchamp", "Clipchamp"),
            ("MSTeams", "Microsoft Teams (gratis)"), ("Microsoft.Todos", "Microsoft To Do"),
            ("Microsoft.Copilot", "App Copilot"), ("Microsoft.549981C3F5F10", "Cortana"),
            ("Microsoft.WindowsFeedbackHub", "Hub di Feedback"), ("Microsoft.WindowsMaps", "Mappe"),
            ("Microsoft.GetHelp", "Assistenza"), ("Microsoft.Getstarted", "Suggerimenti"),
            ("Microsoft.MicrosoftOfficeHub", "Microsoft 365 (Office)"), ("Microsoft.People", "Contatti"),
            ("Microsoft.MixedReality.Portal", "Portale realtà mista"), ("Microsoft.Microsoft3DViewer", "Visualizzatore 3D"),
            ("Microsoft.3DBuilder", "3D Builder"), ("Microsoft.MSPaint", "Paint 3D"),
            ("Microsoft.ZuneVideo", "Film e TV"), ("Microsoft.SkypeApp", "Skype"),
            ("Microsoft.PowerAutomateDesktop", "Power Automate"), ("Microsoft.Windows.DevHome", "Dev Home"),
            ("Microsoft.Office.OneNote", "OneNote per Windows 10"), ("microsoft.windowscommunicationsapps", "Posta e Calendario (vecchia)"),
            ("Microsoft.Whiteboard", "Whiteboard"), ("Microsoft.MicrosoftJournal", "Journal"),
            ("Microsoft.LearnHub", "Learn Hub"), ("Microsoft.Loop", "Loop"), ("Microsoft.Designer", "Designer"),
            ("MicrosoftCorporationII.MicrosoftFamily", "Family"), ("Microsoft.OneConnect", "OneConnect"),
            ("Microsoft.YourPhone", "Collegamento al telefono"),
        };
        foreach (var (pkg, label) in apps)
            list.Add(new Tweak
            {
                Id = "appx." + pkg.ToLowerInvariant(), Category = Debloat, Risk = Risk.Basso,
                Name = "Rimuovi «" + label + "»",
                Description = "Toglie l'app dal tuo account. Si può rimettere con Annulla o dal Microsoft Store.",
                Ops = new Op[] { new AppxOp(pkg, label) },
            });

        // ----------------------------------------------------------------- Servizi in background
        // Solo «Manuale», mai «Disattivato»: se un programma ne ha bisogno, Windows lo avvia lo stesso.
        // Esclusi: Defender, Update, firewall, stampa (hai una stampante HP), rete, audio, Windows Hello.
        const string ManualNote = " Diventa «Manuale»: non parte più da solo all'accensione, ma Windows lo avvia se serve.";
        list.AddRange(new[]
        {
            new Tweak { Id = "svc.xbox", Category = Servizi, Risk = Risk.Basso, After = "riavvio",
                Name = "Servizi Xbox solo quando servono",
                Description = "Accesso, salvataggi in cloud e rete Xbox." + ManualNote + " App Xbox e Game Pass continuano a funzionare.",
                Ops = new Op[] { new ServiceManualOp("XblAuthManager", "XblGameSave", "XboxNetApiSvc", "XboxGipSvc") } },
            new Tweak { Id = "svc.trkwks", Category = Servizi, Risk = Risk.Basso, After = "riavvio",
                Name = "Tracciamento collegamenti tra PC",
                Description = "Aggiorna i collegamenti a file spostati su altri PC della rete (servizio TrkWks). A casa non serve quasi mai." + ManualNote,
                Ops = new Op[] { new ServiceManualOp("TrkWks") } },
            new Tweak { Id = "svc.maps", Category = Servizi, Risk = Risk.Basso, After = "riavvio",
                Name = "Mappe offline",
                Description = "Scarica e aggiorna le mappe offline di Windows (servizio MapsBroker)." + ManualNote,
                Ops = new Op[] { new ServiceManualOp("MapsBroker") } },
            new Tweak { Id = "svc.pca", Category = Servizi, Risk = Risk.Basso, After = "riavvio",
                Name = "Assistente compatibilità programmi",
                Description = "Controlla i programmi vecchi e propone impostazioni di compatibilità (servizio PcaSvc)." + ManualNote,
                Ops = new Op[] { new ServiceManualOp("PcaSvc") } },
            new Tweak { Id = "svc.fax", Category = Servizi, Risk = Risk.Basso, After = "riavvio",
                Name = "Fax",
                Description = "Invio e ricezione di fax dal PC (servizio Fax)." + ManualNote,
                Ops = new Op[] { new ServiceManualOp("Fax") } },
            new Tweak { Id = "svc.wmpnet", Category = Servizi, Risk = Risk.Basso, After = "riavvio",
                Name = "Condivisione multimediale di Windows Media Player",
                Description = "Condivide musica e video con altri dispositivi della rete (servizio WMPNetworkSvc)." + ManualNote,
                Ops = new Op[] { new ServiceManualOp("WMPNetworkSvc") } },
        });

        return list.ToArray();
    }

    /// <summary>Controllo di coerenza del catalogo (nessuna lettura del sistema).</summary>
    public static List<string> SelfCheck()
    {
        var errors = new List<string>();
        foreach (var g in Tweaks.GroupBy(t => t.Id).Where(g => g.Count() > 1)) errors.Add("ID doppio: " + g.Key);
        foreach (var t in Tweaks)
        {
            if (t.NeedsAdmin && t.Ops.Any(o => !o.NeedsAdmin))
                errors.Add($"{t.Id}: mescola modifiche di sistema e del tuo account");
            if (!Categories.All.Contains(t.Category)) errors.Add($"{t.Id}: categoria sconosciuta");
        }
        foreach (var a in Actions.All)
            if (!Categories.All.Contains(a.Category)) errors.Add($"{a.Id}: categoria sconosciuta");
        return errors;
    }
}
