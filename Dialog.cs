using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Quieto;

public enum DialogKind { Info, Success, Warning, Error, Question }

/// <summary>Finestre di messaggio nello stile di Quieto, al posto di quelle grigie di Windows.</summary>
public static class Dialog
{
    /// <summary>Messaggio con un solo pulsante.</summary>
    public static void Show(Window? owner, string title, string text, DialogKind kind = DialogKind.Info) =>
        Run(owner, title, text, kind, "OK", null);

    /// <summary>Domanda: true se l'utente sceglie il pulsante principale.</summary>
    public static bool Ask(Window? owner, string title, string text, string yes = "Continua", string no = "Annulla",
        DialogKind kind = DialogKind.Question) => Run(owner, title, text, kind, yes, no);

    /// <summary>Testo lungo (anteprima, risultati), con scorrimento e carattere a larghezza fissa.</summary>
    public static void ShowText(Window? owner, string title, string text)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12,
            Padding = new Thickness(14), BorderThickness = new Thickness(0),
            Background = R("Bg"), Foreground = R("Text"), CaretBrush = R("Accent"),
            SelectionBrush = R("Accent"), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        var holder = new Border
        {
            Child = box, CornerRadius = new CornerRadius(10), BorderBrush = R("Line"), BorderThickness = new Thickness(1),
            Background = R("Bg"), Height = 400, ClipToBounds = true,
        };
        Build(owner, title, holder, DialogKind.Info, "Chiudi", null, 760);
    }

    // ------------------------------------------------------------------ interno

    static bool Run(Window? owner, string title, string text, DialogKind kind, string yes, string? no)
    {
        var body = new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 13.5, LineHeight = 20,
            Foreground = R("Muted"), FontFamily = (FontFamily)Application.Current.FindResource("Ui"),
        };
        FrameworkElement content = body;
        if (text.Length > 600)
            content = new ScrollViewer { Content = body, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        return Build(owner, title, content, kind, yes, no, 460);
    }

    static bool Build(Window? owner, string title, FrameworkElement content, DialogKind kind, string yes, string? no, double width)
    {
        owner ??= Application.Current.MainWindow;
        var (glyph, color, soft) = kind switch
        {
            DialogKind.Success => ("", R("Accent"), R("AccentSoft")),
            DialogKind.Warning => ("", R("Amber"), R("AmberSoft")),
            DialogKind.Error => ("", R("Red"), new SolidColorBrush(Color.FromRgb(0x2B, 0x15, 0x17))),
            DialogKind.Question => ("", R("Accent"), R("AccentSoft")),
            _ => ("", R("Accent"), R("AccentSoft")),
        };

        var win = new Window
        {
            Owner = owner?.IsLoaded == true ? owner : null, Title = title,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, SizeToContent = SizeToContent.WidthAndHeight, ShowInTaskbar = false,
            WindowStartupLocation = owner?.IsLoaded == true ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            FontFamily = (FontFamily)Application.Current.FindResource("Ui"),
        };
        bool result = false;

        // Icona in un cerchio colorato
        var icon = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(20), Background = soft,
            BorderBrush = color, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 18,
                Foreground = color, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var head = new TextBlock
        {
            Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = R("Text"), TextWrapping = TextWrapping.Wrap,
            FontFamily = (FontFamily)Application.Current.FindResource("UiDisplay"), VerticalAlignment = VerticalAlignment.Center,
        };
        var close = new Button
        {
            Content = new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 11 },
            Style = (Style)Application.Current.FindResource("BtnLink"), VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(12, 2, 0, 0), ToolTip = "Chiudi",
        };
        close.Click += (_, _) => win.Close();

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(icon, Dock.Left); DockPanel.SetDock(close, Dock.Right);
        icon.Margin = new Thickness(0, 0, 14, 0);
        top.Children.Add(icon); top.Children.Add(close); top.Children.Add(head);

        // Pulsanti
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (no is not null)
        {
            var bNo = new Button { Content = no, Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, MinWidth = 96 };
            bNo.Click += (_, _) => win.Close();
            buttons.Children.Add(bNo);
        }
        var bYes = new Button
        {
            Content = yes, Style = (Style)Application.Current.FindResource("BtnPrimary"), IsDefault = true, MinWidth = 96,
            Margin = new Thickness(no is null ? 0 : 10, 0, 0, 0), IsCancel = no is null,
        };
        if (kind == DialogKind.Warning || kind == DialogKind.Error)
        {
            // Pulsante principale ambra o rosso, per far capire che c'è attenzione
            bYes.Background = color; bYes.Effect = new DropShadowEffect
            {
                Color = ((SolidColorBrush)color).Color, BlurRadius = 16, ShadowDepth = 0, Opacity = 0.25,
            };
            bYes.Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x10, 0x05));
        }
        bYes.Click += (_, _) => { result = true; win.Close(); };
        buttons.Children.Add(bYes);

        // Indentazione del contenuto sotto il titolo, allineata al testo
        content.Margin = new Thickness(54, 0, 0, 22);
        if (width > 500) content.Margin = new Thickness(0, 0, 0, 18);

        var stack = new StackPanel();
        stack.Children.Add(top); stack.Children.Add(content); stack.Children.Add(buttons);

        // Linea colorata in alto
        var accentBar = new Border
        {
            Height = 3, CornerRadius = new CornerRadius(14, 14, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            Background = new LinearGradientBrush(((SolidColorBrush)color).Color, Color.FromArgb(0, 0, 0, 0), 0),
        };
        var grid = new Grid();
        grid.Children.Add(new Border { Padding = new Thickness(24, 22, 22, 20), Child = stack });
        grid.Children.Add(accentBar);

        var card = new Border
        {
            Width = width, Background = R("Card"), BorderBrush = R("LineStrong"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Margin = new Thickness(24), Child = grid,
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.55, Color = Colors.Black },
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.96, 0.96), Opacity = 0,
        };
        card.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { win.DragMove(); } catch { } };
        win.Content = card;
        win.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        win.Loaded += (_, _) =>
        {
            var d = new Duration(TimeSpan.FromMilliseconds(160));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            card.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
            var st = (ScaleTransform)card.RenderTransform;
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, d) { EasingFunction = ease });
            bYes.Focus();
        };

        // Oscura leggermente la finestra principale mentre il messaggio è aperto
        var dim = win.Owner?.Content as UIElement;
        if (dim is not null) dim.Opacity = 0.55;
        try { win.ShowDialog(); }
        finally { if (dim is not null) dim.Opacity = 1; }
        return result;
    }

    static Brush R(string key) => (Brush)Application.Current.FindResource(key);
}
