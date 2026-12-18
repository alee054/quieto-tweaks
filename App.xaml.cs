using System.Windows;
using Quieto.Core;

namespace Quieto;

public partial class App : Application
{
    void OnStartup(object sender, StartupEventArgs e)
    {
        // Modo helper: avviato con permessi di amministratore, lavora e si chiude senza finestre.
        if (e.Args.Length == 2 && e.Args[0] == "--worker")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(Worker.RunFromFile(e.Args[1]));
            return;
        }
        // Controllo del catalogo, senza leggere o toccare il sistema.
        if (e.Args.Length == 1 && e.Args[0] == "--check")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var errors = Catalog.SelfCheck();
            var report = $"Tweak: {Catalog.Tweaks.Length}, azioni: {Actions.All.Length}, errori: {errors.Count}\n" + string.Join("\n", errors);
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "check.txt"), report);
            Shutdown(errors.Count == 0 ? 0 : 1);
            return;
        }
        // Test automatico: rifiuta di partire fuori dalla macchina virtuale di prova.
        if (e.Args.Length >= 2 && e.Args[0] == "--selftest")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Shutdown(SelfTest.Run(e.Args[1], e.Args.Length > 2 ? e.Args[2] : null));
            return;
        }
        // --pagina "Nome": apre direttamente una sezione (utile per provare la grafica).
        var w = new MainWindow(e.Args.Length == 2 && e.Args[0] == "--pagina" ? e.Args[1] : null);
        w.Show();
    }
}



