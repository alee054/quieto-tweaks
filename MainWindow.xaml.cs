using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Quieto.Core;

namespace Quieto;

public partial class MainWindow : Window
{
    const string NavHome = "Home";
    const string NavLog = "Registro modifiche";
    const string NavRestore = "Punto di ripristino";
    const string NavBios = "Guida BIOS";
    const string NavStartup = "Avvio automatico";
    const string NavRam = "Cosa usa la RAM";
    List<object>? _bios;

    readonly Engine _engine = new();
    readonly List<TweakVm> _tweaks;
    readonly List<ActionVm> _actions;
    readonly Dictionary<string, RadioButton> _nav = new();
    string _current = "";
    string _filter = "all";
    bool _working;

    // grafico
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Queue<double> _cpu = new(), _ram = new();
    const int Samples = 60;

    static readonly Dictionary<string, string> Hints = new()
    {
        [NavHome] = "Panoramica del PC e primi passi. Qui non si cambia niente.",
        [Categories.Prestazioni] = "Impostazioni che rendono Windows più reattivo. Niente trucchi nascosti nei driver.",
        [Categories.Rete] = "Due impostazioni utili e alcune riparazioni da usare quando la connessione fa i capricci.",
        [Categories.Debloat] = "Toglie app preinstallate, pubblicità e funzioni IA che non usi. Edge e Store non vengono toccati.",
        [Categories.Pulizia] = "Libera spazio. Prima prova la «Modalità prova» per vedere quanto spazio recuperi.",
        [Categories.Privacy] = "Meno dati inviati a Microsoft. Defender, Windows Update e firewall restano accesi.",
        [NavLog] = "Ogni modifica, annullamento ed errore, con data e ora.",
        [NavRestore] = "La tua rete di sicurezza.",
        [Categories.Servizi] = "Servizi di Windows che partono sempre ma servono di rado. Diventano «Manuale»: Windows li avvia solo se servono.",
        [Categories.Avanzate] = "Tweak che spengono protezioni di sicurezza di Windows. Guadagno quasi nullo, rischio reale. Usali solo se sai cosa fai.",
        [NavStartup] = "Programmi che partono da soli con Windows. Spegnerli qui non li disinstalla: li apri tu quando ti servono.",
        [NavRam] = "Solo da leggere: chi usa la memoria adesso, raggruppato per programma. Quieto non chiude niente.",
        [NavBios] = "Solo da leggere: Quieto non cambia il BIOS. Le impostazioni le cambi tu, a mano, al riavvio.",
    };

    public MainWindow(string? startPage = null)
    {
        InitializeComponent();
        // Su schermi piccoli (es. 1024×768) la finestra non deve uscire dai bordi.
        var wa = SystemParameters.WorkArea;
        Width = Math.Min(Width, wa.Width - 20); Height = Math.Min(Height, wa.Height - 20);
        MinWidth = Math.Min(MinWidth, Width); MinHeight = Math.Min(MinHeight, Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _tweaks = Catalog.Tweaks.Select(t => new TweakVm(t) { Saved = _engine.State.Applied.ContainsKey(t.Id) }).ToList();
        _actions = Actions.All.Select(a => new ActionVm(a)).ToList();
        VersionText.Text = "v" + Updater.Current.ToString(3);
        Updater.CleanupOld();
        Loaded += async (_, _) => { await Task.Delay(3000); await CheckUpdate(false); };

        BuildNav();
        BuildCategoryTiles();
        BuildRestoreSteps();

        AdminInfo.Text = Sys.IsAdmin()
            ? "Aperto come amministratore."
            : "Senza permessi speciali. Windows li chiede solo quando servono.";
        LogBox.Text = Log.ReadAll();
        Log.Line += l => Dispatcher.Invoke(() => { LogBox.AppendText(l + Environment.NewLine); LogBox.ScrollToEnd(); });
        UpdateDryHint();
        UpdateRestoreInfo();

        ChartTitle.Text = LiveStats.CpuName();
        LiveStats.Cpu(); // prima lettura: fa da base
        _timer.Tick += (_, _) => Sample();
        _timer.Start();

        Navigate(startPage is not null && _nav.ContainsKey(startPage) ? startPage : NavHome);
        Loaded += async (_, _) => await RefreshAll();
        Closed += (_, _) => _timer.Stop();
    }

    void OnSourceInitialized(object? s, EventArgs e) => LiveStats.DarkTitleBar(new WindowInteropHelper(this).Handle);

    // ------------------------------------------------------------------ menu laterale
    void BuildNav()
    {
        void Section(string text) => NavHost.Children.Add(new TextBlock
        {
            Text = text.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("Faint"), Margin = new Thickness(26, 16, 0, 6),
        });
        void Item(string key, string glyph, string? label = null)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 14, Margin = new Thickness(0, 0, 12, 0), Foreground = null });
            row.Children.Add(new TextBlock { Text = label ?? key, VerticalAlignment = VerticalAlignment.Center, Foreground = null });
            // i TextBlock senza colore proprio prendono quello della voce (grigio, bianco se scelta)
            foreach (TextBlock t in row.Children) t.SetBinding(TextBlock.ForegroundProperty,
                new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
            var rb = new RadioButton { Style = (Style)FindResource("NavItem"), Content = row, Tag = key };
            rb.Checked += (_, _) => Show(key);
            _nav[key] = rb;
            NavHost.Children.Add(rb);
        }

        Section("Generale");
        Item(NavHome, Glyphs.Home);
        Section("Ottimizzazioni");
        foreach (var c in Categories.All) Item(c, Glyphs.For(c));
        Section("Strumenti");
        Item(NavStartup, Glyphs.Startup);
        Item(NavRam, Glyphs.Ram);
        Item(NavRestore, Glyphs.Restore);
        Item(NavLog, Glyphs.Log);
        Item(NavBios, Glyphs.Bios);
    }

    void Navigate(string key)
    {
        if (_nav.TryGetValue(key, out var rb)) { if (rb.IsChecked == true) Show(key); else rb.IsChecked = true; }
    }

    void OnGoLog(object s, RoutedEventArgs e) => Navigate(NavLog);
    void OnGoRestore(object s, RoutedEventArgs e) => Navigate(NavRestore);

    void Show(string sel)
    {
        _current = sel;
        SectionTitle.Text = sel == NavHome ? "Bentornato" : sel;
        SectionHint.Text = Hints.GetValueOrDefault(sel, "");
        bool isCat = Categories.All.Contains(sel);
        Toolbar.Visibility = isCat ? Visibility.Visible : Visibility.Collapsed;
        HomePanel.Visibility = sel == NavHome ? Visibility.Visible : Visibility.Collapsed;
        ListPanel.Visibility = isCat || sel is NavBios or NavStartup or NavRam ? Visibility.Visible : Visibility.Collapsed;
        LogPanel.Visibility = sel == NavLog ? Visibility.Visible : Visibility.Collapsed;
        RestorePanel.Visibility = sel == NavRestore ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Collapsed;
        if (isCat)
        {
            SearchBox.Text = "";
            FAll.IsChecked = true;
            _filter = "all";
            Refilter();
            ListPanel.ScrollToTop();
        }
        if (sel == NavHome) { UpdateHome(); DrawChart(); }
        if (sel == NavBios) ShowBios();
        if (sel == NavStartup) ShowStartup();
        if (sel == NavRam) ShowRam();
        if (sel == NavLog) LogBox.ScrollToEnd();
    }

    // ------------------------------------------------------------------ filtri e ricerca
    void OnSearch(object s, TextChangedEventArgs e) => Refilter();

    void OnFilter(object s, RoutedEventArgs e)
    {
        _filter = (string)((FrameworkElement)s).Tag;
        Refilter();
    }

    static bool Match(string q, string a, string b) =>
        q.Length == 0 || a.Contains(q, StringComparison.OrdinalIgnoreCase) || b.Contains(q, StringComparison.OrdinalIgnoreCase);

    void Refilter()
    {
        if (!Categories.All.Contains(_current) || FAll is null) return;
        var q = SearchBox.Text.Trim();
        var tw = _tweaks.Where(t => t.T.Category == _current && Match(q, t.Name, t.Description)).ToList();
        var ac = _actions.Where(a => a.A.Category == _current && Match(q, a.Name, a.Description)).ToList();

        FAll.Content = $"Tutti  {tw.Count + ac.Count}";
        FOn.Content = $"Attivi  {tw.Count(t => t.IsActive)}";
        FOff.Content = $"Non attivi  {tw.Count(t => !t.IsActive)}";
        FAct.Content = $"Azioni  {ac.Count}";
        FAct.Visibility = _actions.Any(a => a.A.Category == _current) ? Visibility.Visible : Visibility.Collapsed;

        var items = new List<object>();
        switch (_filter)
        {
            case "on": items.AddRange(tw.Where(t => t.IsActive)); break;
            case "off": items.AddRange(tw.Where(t => !t.IsActive)); break;
            case "act": items.AddRange(ac); break;
            default: items.AddRange(tw); items.AddRange(ac); break;
        }
        Items.ItemsSource = items;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ griglia che si adatta alla larghezza
    void OnListSize(object s, SizeChangedEventArgs e)
    {
        double avail = Math.Max(300, ListPanel.ActualWidth - 14);
        int cols = avail >= 1040 ? 3 : avail >= 620 ? 2 : 1;
        int bcols = avail >= 760 ? 2 : 1;
        Resources["CardW"] = Math.Floor(avail / cols - 12);
        Resources["BiosW"] = Math.Floor(avail / bcols - 12);
        Resources["FullW"] = Math.Floor(avail - 12);
    }

    // ------------------------------------------------------------------ home
    void BuildCategoryTiles()
    {
        foreach (var c in Categories.All)
        {
            int n = _tweaks.Count(t => t.T.Category == c) + _actions.Count(a => a.A.Category == c);
            var tile = new Border { Style = (Style)FindResource("CardHoverBox"), Width = 196, Margin = new Thickness(0, 0, 12, 12), Cursor = Cursors.Hand, Padding = new Thickness(16, 14, 16, 14) };
            var sp = new StackPanel();
            var ic = new Border { Style = (Style)FindResource("IconTile"), HorizontalAlignment = HorizontalAlignment.Left };
            ic.Child = new TextBlock { Text = Glyphs.For(c), Style = (Style)FindResource("Icon"), Foreground = (Brush)FindResource("Accent"), HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(ic);
            sp.Children.Add(new TextBlock { Text = c, FontWeight = FontWeights.SemiBold, FontSize = 13.5, Margin = new Thickness(0, 12, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis });
            sp.Children.Add(new TextBlock { Text = $"{n} voci", Foreground = (Brush)FindResource("Muted"), FontSize = 12 });
            tile.Child = sp;
            var key = c;
            tile.MouseLeftButtonUp += (_, _) => Navigate(key);
            CatTiles.Children.Add(tile);
        }
    }

    void UpdateHome()
    {
        int active = _engine.State.Applied.Count + _engine.State.Startup.Count;
        StatActive.Text = active == 0 ? "Nessuna" : active.ToString();
        StatRestore.Text = _engine.State.LastRestorePoint is { } d ? d.ToString("dd/MM/yyyy HH:mm") : "Mai creato";
        StatDry.Text = IsDry ? "Accesa" : "Spenta";
        StatDry.Foreground = (Brush)FindResource(IsDry ? "Accent" : "Amber");
        StatDrySub.Text = IsDry ? "Modalità prova: i pulsanti mostrano solo un'anteprima" : "Modalità prova: le modifiche sono reali";
        BuildQuick();
        UpdateOptimize();
    }

    // ------------------------------------------------------------------ "Ottimizza per giocare"
    /// <summary>Tweak a rischio basso che aiutano davvero nei giochi. Niente rischio medio o alto.</summary>
    static readonly string[] GameSet =
    {
        "perf.gamecapture", "perf.windowedgames", "perf.powerplan", "perf.pcieaspm", "perf.usbsuspend",
        "perf.usbdevices", "perf.startupdelay", "net.wifipower", "priv.autologgers", "priv.energy",
    };

    List<TweakVm> GameTodo() => _tweaks.Where(t => GameSet.Contains(t.T.Id) && t.Status.CanApply).ToList();

    void UpdateOptimize()
    {
        var known = _tweaks.Where(t => GameSet.Contains(t.T.Id) && t.Status.Kind != StatusKind.Unknown).ToList();
        if (known.Count == 0) { OptimizeText.Text = "Applica in un clic i tweak consigliati per il tuo PC."; return; }
        var avail = known.Count(t => t.Status.Kind != StatusKind.Unavailable);
        var done = known.Count(t => t.Status.Kind == StatusKind.Active);
        var todo = GameTodo().Count;
        OptimizeText.Text = todo == 0
            ? $"Fatto: tutti i {avail} tweak consigliati sono già attivi."
            : $"{done} di {avail} tweak consigliati già attivi. Ne mancano {todo}: rischio basso, tutti annullabili.";
        OptimizeBtn.IsEnabled = todo > 0;
    }

    async void OnOptimize(object s, RoutedEventArgs e)
    {
        if (_working) return;
        var todo = GameTodo();
        if (todo.Count == 0) { Dialog.Show(this, "Già ottimizzato", "Tutti i tweak consigliati sono già attivi.", DialogKind.Success); return; }
        if (!IsDry && !Dialog.Ask(this, "Ottimizza per giocare",
                $"Applico {todo.Count} tweak a rischio basso:\n\n" + string.Join("\n", todo.Select(t => "•  " + t.Name)) +
                "\n\nPrima creo un punto di ripristino. Puoi annullare tutto quando vuoi.", "Ottimizza ora", "Annulla")) return;
        var res = await Go("Ottimizza per giocare", todo.Select(t => new WorkTask(Kinds.Apply, t.T.Id)).ToList());
        if (IsDry || res is null) return;
        await RefreshAll();
        var ok = res.Count(r => r.Kind == Kinds.Apply && r.Ok);
        if (res.All(r => r.Ok))
            Dialog.Show(this, "Fatto!", $"{ok} tweak applicati. Alcuni funzionano del tutto dopo il riavvio del PC.", DialogKind.Success);
    }

    void BuildQuick()
    {
        QuickList.Children.Clear();
        var steps = new (string Title, string Sub, bool Done, string Go)[]
        {
            ("Crea un punto di ripristino", "La rete di sicurezza prima di tutto", _engine.State.LastRestorePoint is not null, NavRestore),
            ("Prova senza rischi", "Con la Modalità prova vedi cosa cambierebbe", true, Categories.Prestazioni),
            ("Applica il primo tweak", "Ogni modifica si può annullare", _engine.State.Applied.Count > 0, Categories.Prestazioni),
            ("Togli le app che non usi", "Edge e Store non vengono toccati", _tweaks.Any(t => t.T.Category == Categories.Debloat && t.Saved), Categories.Debloat),
            ("Leggi la guida BIOS", "Consigli per la tua scheda madre", false, NavBios),
        };
        foreach (var st in steps)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var dot = new Border
            {
                Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 2, 12, 0), VerticalAlignment = VerticalAlignment.Top,
                BorderThickness = new Thickness(1.5), BorderBrush = (Brush)FindResource(st.Done ? "Accent" : "LineStrong"),
                Background = st.Done ? (Brush)FindResource("AccentSoft") : Brushes.Transparent,
            };
            if (st.Done) dot.Child = new TextBlock { Text = "", Style = (Style)FindResource("Icon"), FontSize = 10, Foreground = (Brush)FindResource("Accent"), HorizontalAlignment = HorizontalAlignment.Center };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            var txt = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            txt.Children.Add(new TextBlock { Text = st.Title, FontWeight = FontWeights.SemiBold, FontSize = 13 });
            txt.Children.Add(new TextBlock { Text = st.Sub, Foreground = (Brush)FindResource("Muted"), FontSize = 11.5, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(txt);
            var go = st.Go;
            row.MouseLeftButtonUp += (_, _) => Navigate(go);
            QuickList.Children.Add(row);
        }
    }

    // ------------------------------------------------------------------ grafico CPU / RAM
    void Sample()
    {
        void Push(Queue<double> q, double v) { q.Enqueue(v); while (q.Count > Samples) q.Dequeue(); }
        Push(_cpu, LiveStats.Cpu());
        var ram = LiveStats.Ram();
        Push(_ram, ram.Percent);
        if (_current != NavHome || !IsVisible) return;
        ChartNow.Text = ChartRam.IsChecked == true
            ? $"In uso {ram.UsedGb:0.0} GB di {ram.TotalGb:0.0} GB  ·  {ram.Percent:0}%"
            : $"Utilizzo attuale {_cpu.Last():0}%";
        DrawChart();
    }

    void OnChartMode(object s, RoutedEventArgs e)
    {
        if (ChartTitle is null) return;
        ChartTitle.Text = ChartRam.IsChecked == true ? "Memoria RAM" : LiveStats.CpuName();
        DrawChart();
    }

    void OnChartSize(object s, SizeChangedEventArgs e) => DrawChart();

    void DrawChart()
    {
        if (Chart is null || Chart.ActualWidth < 50) return;
        Chart.Children.Clear();
        double w = Chart.ActualWidth, h = Chart.ActualHeight, left = 34, bottom = 4;
        double pw = w - left, ph = h - bottom - 8;
        var faint = (Brush)FindResource("Faint");
        var line = (Brush)FindResource("Line");

        foreach (var p in new[] { 0, 25, 50, 75, 100 })
        {
            double y = 8 + ph - ph * p / 100.0;
            Chart.Children.Add(new Line { X1 = left, X2 = w, Y1 = y, Y2 = y, Stroke = line, StrokeThickness = 1, StrokeDashArray = p == 0 ? null : new DoubleCollection { 3, 4 } });
            var lbl = new TextBlock { Text = p + "%", FontSize = 10, Foreground = faint };
            Canvas.SetLeft(lbl, 0); Canvas.SetTop(lbl, y - 7);
            Chart.Children.Add(lbl);
        }

        var data = (ChartRam.IsChecked == true ? _ram : _cpu).ToArray();
        if (data.Length < 2) return;
        double step = pw / (Samples - 1);
        double x0 = left + pw - step * (data.Length - 1);
        var pts = new PointCollection();
        for (int i = 0; i < data.Length; i++) pts.Add(new Point(x0 + i * step, 8 + ph - ph * data[i] / 100.0));

        var area = new PointCollection(pts) { new Point(pts[^1].X, 8 + ph), new Point(pts[0].X, 8 + ph) };
        var fill = new LinearGradientBrush(Color.FromArgb(0x55, 0x3E, 0xE0, 0xB0), Color.FromArgb(0x00, 0x3E, 0xE0, 0xB0), 90);
        Chart.Children.Add(new Polygon { Points = area, Fill = fill });
        Chart.Children.Add(new Polyline { Points = pts, Stroke = (Brush)FindResource("Accent"), StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
        var last = pts[^1];
        var dotE = new Ellipse { Width = 8, Height = 8, Fill = (Brush)FindResource("Accent") };
        Canvas.SetLeft(dotE, last.X - 4); Canvas.SetTop(dotE, last.Y - 4);
        Chart.Children.Add(dotE);
    }

    // ------------------------------------------------------------------ modalità prova
    bool IsDry => DryRun.IsChecked == true;

    void UpdateDryHint()
    {
        DryHint.Text = IsDry
            ? "Accesa: vedi solo cosa cambierebbe. Non viene toccato niente."
            : "Spenta: i pulsanti cambiano davvero il sistema.";
        DryHint.Foreground = (Brush)FindResource(IsDry ? "Muted" : "Amber");
        DryCard.BorderBrush = (Brush)FindResource(IsDry ? "Line" : "Amber");
        if (StatDry is not null && _current == NavHome) UpdateHome();
    }

    void OnDryChanged(object s, RoutedEventArgs e)
    {
        if (DryHint is null) return;
        UpdateDryHint();
        Log.Write(IsDry ? "Modalità prova accesa." : "Modalità prova spenta: le modifiche saranno reali.");
    }

    void UpdateRestoreInfo() =>
        LastRestore.Text = _engine.State.LastRestorePoint is { } d
            ? $"Ultimo punto di ripristino creato da Quieto: {d:dd/MM/yyyy HH:mm}"
            : "Quieto non ha ancora creato punti di ripristino.";

    void BuildRestoreSteps()
    {
        var steps = new[]
        {
            "Prima del primo tweak di ogni sessione crea un punto di ripristino di Windows. Se non ci riesce, si ferma e non cambia niente.",
            "Prima di ogni modifica salva il valore originale (file stato.json nella cartella dei dati di Quieto).",
            "«Annulla» rimette proprio quel valore. «Annulla tutto» lo fa per tutto, dall'ultima modifica alla prima.",
            "Se qualcosa va storto davvero, puoi tornare al punto di ripristino con il pulsante qui sotto.",
        };
        for (int i = 0; i < steps.Length; i++)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var n = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = (Brush)FindResource("Raised"), Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top };
            n.Child = new TextBlock { Text = (i + 1).ToString(), FontSize = 11, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Accent") };
            DockPanel.SetDock(n, Dock.Left);
            row.Children.Add(n);
            row.Children.Add(new TextBlock { Text = steps[i], TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Muted"), FontSize = 12.5, LineHeight = 18 });
            RestoreSteps.Children.Add(row);
        }
    }

    // ------------------------------------------------------------------ stato
    async Task RefreshAll()
    {
        await RunBusy("Leggo lo stato attuale del PC…", async () =>
        {
            AppxCache.Invalidate();
            foreach (var vm in _tweaks)
            {
                var st = await Task.Run(() => _engine.Read(vm.T));
                vm.Status = st;
                vm.Saved = _engine.State.Applied.ContainsKey(vm.T.Id);
            }
        });
        StatusLine.Text = $"Stato letto. {_engine.State.Applied.Count} modifiche di Quieto attive.";
        AfterChange();
    }

    async Task RefreshOne(TweakVm vm)
    {
        vm.Status = await Task.Run(() => _engine.Read(vm.T));
        vm.Saved = _engine.State.Applied.ContainsKey(vm.T.Id);
        AfterChange();
    }

    /// <summary>Aggiorna contatori dei filtri e home dopo un cambio di stato.</summary>
    void AfterChange()
    {
        if (Categories.All.Contains(_current)) Refilter();
        if (_current == NavHome) UpdateHome();
    }

    async void OnRefresh(object s, RoutedEventArgs e) => await RefreshAll();

    // ------------------------------------------------------------------ esecuzione comune
    async Task RunBusy(string message, Func<Task> work)
    {
        _working = true;
        StatusLine.Text = message;
        Busy.Visibility = Visibility.Visible;
        RefreshBtn.IsEnabled = UndoAllBtn.IsEnabled = false;
        foreach (var t in _tweaks) t.Busy = true;
        foreach (var a in _actions) a.Busy = true;
        try { await work(); }
        catch (Exception ex)
        {
            Log.Write("Errore inatteso: " + ex.Message);
            Dialog.Show(this, "Qualcosa è andato storto", ex.Message, DialogKind.Error);
        }
        finally
        {
            foreach (var t in _tweaks) t.Busy = false;
            foreach (var a in _actions) a.Busy = false;
            RefreshBtn.IsEnabled = UndoAllBtn.IsEnabled = true;
            Busy.Visibility = Visibility.Collapsed;
            _working = false;
        }
    }

    /// <summary>Modalità prova: mostra il piano. Altrimenti esegue e riassume.</summary>
    async Task<List<WorkResult>?> Go(string title, List<WorkTask> tasks)
    {
        if (IsDry)
        {
            string plan = "";
            await RunBusy("Preparo l'anteprima…", async () => plan = await Task.Run(() => _engine.Plan(tasks)));
            Log.Write($"PROVA «{title}»:\n    " + plan.Replace("\n", "\n    "));
            StatusLine.Text = "Anteprima mostrata. Niente è stato cambiato.";
            ShowText("Modalità prova – " + title, plan);
            return null;
        }
        List<WorkResult> results = new();
        await RunBusy("Lavoro in corso… (Windows potrebbe chiederti il permesso)", async () =>
            results = await Task.Run(() => _engine.Execute(tasks)));
        UpdateRestoreInfo();
        var failed = results.Where(r => !r.Ok).ToList();
        StatusLine.Text = failed.Count == 0 ? $"Fatto: {title}." : $"Problemi con: {title}. Vedi il registro.";
        if (failed.Count > 0)
            Dialog.Show(this, "Non completato", string.Join("\n\n", failed.Select(f => f.Message).Distinct()), DialogKind.Warning);
        return results;
    }

    // ------------------------------------------------------------------ pulsanti tweak
    async void OnApply(object s, RoutedEventArgs e)
    {
        if (_working || ((FrameworkElement)s).Tag is not TweakVm vm) return;
        if (vm.T.Warning is { } w && !IsDry &&
            !Dialog.Ask(this, vm.Name, w, "Applica", "Annulla", DialogKind.Warning)) return;
        await Go(vm.Name, new() { new WorkTask(Kinds.Apply, vm.T.Id) });
        if (!IsDry) await RefreshOne(vm);
    }

    async void OnRevert(object s, RoutedEventArgs e)
    {
        if (_working || ((FrameworkElement)s).Tag is not TweakVm vm) return;
        if (!_engine.State.Applied.TryGetValue(vm.T.Id, out var rec)) return;
        await Go("Annulla " + vm.Name, new() { new WorkTask(Kinds.Revert, vm.T.Id, rec.Backups) });
        if (!IsDry) await RefreshOne(vm);
    }

    async void OnUndoAll(object s, RoutedEventArgs e)
    {
        if (_working) return;
        var recs = _engine.State.Applied.Values.OrderByDescending(r => r.Order).ToList();
        var starts = _engine.State.Startup.OrderByDescending(kv => kv.Value.Order).ToList();
        if (recs.Count + starts.Count == 0) { Dialog.Show(this, "Niente da annullare", "Quieto non ha modifiche attive.", DialogKind.Info); return; }
        if (!IsDry && !Dialog.Ask(this, "Annulla tutto", $"Rimetto com'erano {recs.Count + starts.Count} impostazioni, dall'ultima alla prima.",
                "Annulla tutto", "Lascia così", DialogKind.Question)) return;
        var all = recs.Select(r => (r.Order, Task: new WorkTask(Kinds.Revert, r.Id, r.Backups)))
            .Where(x => Catalog.Find(x.Task.Id) is not null)
            .Concat(starts.Select(kv => (kv.Value.Order, Task: new WorkTask(Kinds.StartupRestore, kv.Key, new() { kv.Value.Backup }))))
            .OrderByDescending(x => x.Order).Select(x => x.Task).ToList();
        await Go("Annulla tutto", all);
        if (!IsDry) { await RefreshAll(); if (_current == NavStartup) ShowStartup(); }
    }

    // ------------------------------------------------------------------ pulsanti azione
    async void OnRunAction(object s, RoutedEventArgs e)
    {
        if (_working || ((FrameworkElement)s).Tag is not ActionVm vm) return;
        if (vm.A.Confirm is { } c && !IsDry &&
            !Dialog.Ask(this, vm.Name, c, "Continua", "Annulla", DialogKind.Warning)) return;
        var res = await Go(vm.Name, new() { new WorkTask(Kinds.Action, vm.A.Id) });
        var r = res?.FirstOrDefault(x => x.Kind == Kinds.Action);
        if (r is null) return;
        vm.StatusText = (r.Ok ? "Ultima esecuzione: " : "Errore: ") + FirstLine(r.Message);
        if (r.Ok && r.Message.Contains('\n')) ShowText(vm.Name, r.Message);
    }

    static string FirstLine(string s) { var l = s.Split('\n')[0]; return l.Length > 160 ? l[..160] + "…" : l; }

    // ------------------------------------------------------------------ ripristino
    async void OnCreateRestore(object s, RoutedEventArgs e)
    {
        if (_working) return;
        var res = await Go("Crea punto di ripristino", new() { new WorkTask(Kinds.Restore, "restore") });
        if (res?.FirstOrDefault() is { Ok: true } r) Dialog.Show(this, "Punto di ripristino creato", r.Message + "\n\nSe qualcosa va storto, puoi tornare a questo momento.", DialogKind.Success);
    }

    async void OnEnableRestore(object s, RoutedEventArgs e)
    {
        if (_working) return;
        if (!IsDry && !Dialog.Ask(this, "Accendere la Protezione sistema?", "La accendo sul disco C:. Windows userà un po' di spazio per i punti di ripristino.",
                "Accendi", "Annulla", DialogKind.Question)) return;
        await Go("Accendi Protezione sistema", new() { new WorkTask(Kinds.EnableRestore, "c") });
    }

    void OnOpenRstrui(object s, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(Sys.SysExe("rstrui.exe")) { UseShellExecute = true });

    void OnOpenLog(object s, RoutedEventArgs e)
    {
        if (!File.Exists(Log.FilePath)) Log.Write("Registro creato.");
        Process.Start(new ProcessStartInfo(Log.FilePath) { UseShellExecute = true });
    }

    // ------------------------------------------------------------------ finestra di testo
    void ShowText(string title, string text) => Dialog.ShowText(this, title, text);

    // ------------------------------------------------------------------ guida BIOS (sola lettura)
    async void ShowBios()
    {
        if (_bios is null)
        {
            var cards = BiosGuide.All.Select(t => new BiosVm(t)).ToList();
            _bios = new List<object> { new BiosHeader("Il tuo PC") };
            var intro = new BiosVm(new BiosTip("", "Prima di iniziare", "Sto leggendo scheda madre e BIOS…", "", "", Risk.Basso, ""));
            _bios.Add(intro);
            foreach (var g in BiosGuide.Groups)
            {
                _bios.Add(new BiosHeader(g));
                _bios.AddRange(cards.Where(c => c.B.Group == g));
            }
            Items.ItemsSource = _bios;
            // Le letture (WMI) possono richiedere un secondo: le faccio fuori dal thread della finestra.
            var introText = await Task.Run(BiosGuide.Intro);
            _bios[1] = new BiosVm(new BiosTip("", "Prima di iniziare", introText, "", "", Risk.Basso, ""));
            foreach (var c in cards.Where(c => c.B.Detect is not null))
                c.State = await Task.Run(c.B.Detect!);
        }
        if (_current != NavBios) return;
        Items.ItemsSource = null;
        Items.ItemsSource = _bios;
        ListPanel.ScrollToTop();
    }

    // ------------------------------------------------------------------ avvio automatico

    async void ShowStartup()
    {
        Items.ItemsSource = new List<object> { new RamSummary("Leggo i programmi di avvio…", "") };
        var (items, ram) = await Task.Run(() =>
        {
            var list = Startup.List();
            var mem = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in System.Diagnostics.Process.GetProcesses())
                using (p) try { mem[p.ProcessName] = mem.GetValueOrDefault(p.ProcessName) + p.WorkingSet64; } catch { }
            return (list, mem);
        });
        if (_current != NavStartup) return;
        var vms = items.Select(s =>
        {
            var exe = Startup.ExePath(s.Command);
            var r = exe is null ? "" : ram.TryGetValue(System.IO.Path.GetFileNameWithoutExtension(exe), out var b) ? $"Adesso usa {b / (1 << 20)} MB" : "";
            return new StartupVm(s, _engine.State.Startup.GetValueOrDefault(s.Key)?.Backup, r);
        }).ToList();
        int on = vms.Count(v => v.IsOn && !v.S.Protected);
        var list = new List<object>
        {
            new RamSummary($"{vms.Count} voci, {on} partono con Windows",
                "Spegni quelle che non ti servono appena accendi il PC (launcher di giochi, chat, VPN, desktop remoto). " +
                "Restano installate e le apri quando vuoi. Le app del Microsoft Store si gestiscono in Impostazioni › App › Avvio."),
        };
        list.AddRange(vms.OrderByDescending(v => v.IsOn).ThenBy(v => v.Name));
        Items.ItemsSource = list;
        EmptyText.Visibility = Visibility.Collapsed;
    }

    async void OnStartupToggle(object s, RoutedEventArgs e)
    {
        if (_working || ((FrameworkElement)s).Tag is not StartupVm vm) return;
        var kind = vm.IsOn ? Kinds.StartupOff : Kinds.StartupOn;
        await Go((vm.IsOn ? "Spegni avvio: " : "Riaccendi avvio: ") + vm.Name, new() { new WorkTask(kind, vm.Key) });
        if (!IsDry) { ShowStartup(); AfterChange(); }
    }

    async void OnStartupRestore(object s, RoutedEventArgs e)
    {
        if (_working || ((FrameworkElement)s).Tag is not StartupVm vm || vm.Original is null) return;
        await Go("Annulla avvio: " + vm.Name, new() { new WorkTask(Kinds.StartupRestore, vm.Key, new() { vm.Original }) });
        if (!IsDry) { ShowStartup(); AfterChange(); }
    }

    // ------------------------------------------------------------------ cosa usa la RAM (sola lettura)
    async void ShowRam()
    {
        Items.ItemsSource = new List<object> { new RamSummary("Leggo i processi…", "") };
        var (progs, total) = await Task.Run(Memory.Snapshot);
        if (_current != NavRam) return;
        var ram = LiveStats.Ram();
        long max = progs.Count > 0 ? progs[0].Bytes : 1;
        int startup = progs.Count(p => p.StartsWithWindows && !p.IsWindows);
        var list = new List<object>
        {
            new RamSummary($"{total} processi · RAM usata {ram.UsedGb:0.0} di {ram.TotalGb:0.0} GB ({ram.Percent:0}%)",
                "Il numero di processi conta poco: molti sono piccoli pezzi di Windows. Contano i programmi grandi che restano aperti in sottofondo. " +
                (startup > 0 ? $"{startup} programmi qui sotto partono con Windows: li puoi spegnere in «Avvio automatico». " : "") +
                "I valori sono la memoria in uso adesso, circa (come in Gestione attività)."),
        };
        list.AddRange(progs.Take(40).Select(p => new ProcVm(p, max)));
        Items.ItemsSource = list;
        EmptyText.Visibility = Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ Aggiornamenti da GitHub
    Updater.Release? _release;
    bool _checking;

    async Task CheckUpdate(bool manual)
    {
        if (_checking) return;
        _checking = true;
        try
        {
            if (manual) StatusLine.Text = "Controllo se c'è una versione nuova…";
            _release = await Updater.CheckAsync();
            if (_release is null)
            {
                UpdateCard.Visibility = Visibility.Collapsed;
                if (manual) StatusLine.Text = $"Hai già l'ultima versione (v{Updater.Current.ToString(3)}).";
                return;
            }
            UpdateTitle.Text = $"Nuova versione v{_release.Version.ToString(3)}";
            UpdateText.Text = $"Tu hai la v{Updater.Current.ToString(3)}. Le tue modifiche e il registro restano come sono.";
            UpdateCard.Visibility = Visibility.Visible;
            if (manual) StatusLine.Text = $"C'è la versione v{_release.Version.ToString(3)}.";
        }
        catch (Exception ex)
        {
            // Senza internet o con GitHub non raggiungibile: in silenzio, tranne se l'ha chiesto l'utente.
            if (manual) StatusLine.Text = "Non riesco a controllare gli aggiornamenti: " + ex.Message;
        }
        finally { _checking = false; }
    }

    async void OnVersionClick(object sender, System.Windows.Input.MouseButtonEventArgs e) => await CheckUpdate(true);

    void OnUpdateNotes(object sender, RoutedEventArgs e)
    {
        if (_release is null) return;
        var notes = string.IsNullOrWhiteSpace(_release.Notes) ? "(nessuna nota)" : _release.Notes;
        Dialog.Show(this, $"Novità di Quieto v{_release.Version.ToString(3)}", notes, DialogKind.Info);
    }

    async void OnUpdate(object sender, RoutedEventArgs e)
    {
        if (_release is null) return;
        if (!Dialog.Ask(this, $"Aggiornare a v{_release.Version.ToString(3)}?",
                "Scarico la nuova versione da GitHub, controllo che il file sia integro e riapro l'app.", "Aggiorna ora", "Più tardi", DialogKind.Question)) return;
        UpdateBtn.IsEnabled = false;
        Busy.Visibility = Visibility.Visible;
        try
        {
            await Updater.PrepareAndRestartAsync(_release, new Progress<string>(m => StatusLine.Text = m));
            Log.Write($"Aggiornamento a v{_release.Version.ToString(3)} avviato.");
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Aggiornamento non riuscito.";
            Dialog.Show(this, "Aggiornamento non riuscito", ex.Message, DialogKind.Error);
            UpdateBtn.IsEnabled = true;
        }
        finally { Busy.Visibility = Visibility.Collapsed; }
    }
}

