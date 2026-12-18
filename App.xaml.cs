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
        // --aggiorna: come il pulsante "Aggiorna ora", ma senza finestra. Scrive l'esito in aggiorna.txt.
        if (e.Args.Length == 1 && e.Args[0] == "--aggiorna")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var outFile = Path.Combine(AppContext.BaseDirectory, "aggiorna.txt");
            _ = Task.Run(async () =>
            {
                int code = 0;
                void Step(string m) => File.AppendAllText(outFile, DateTime.Now.ToString("HH:mm:ss ") + m + Environment.NewLine);
                try
                {
                    File.WriteAllText(outFile, "");
                    Step($"Versione attuale {Updater.Current.ToString(3)}. Controllo GitHub…");
                    var r = await Updater.CheckAsync();
                    if (r is null) Step("Nessun aggiornamento.");
                    else
                    {
                        Step($"Trovata {r.Version.ToString(3)}.");
                        await Updater.PrepareAndRestartAsync(r, new Progress<string>(Step));
                        Step("File pronto e controllato. Mi chiudo e lo script sostituisce l'exe.");
                    }
                }
                catch (Exception ex) { Step("Errore: " + ex.Message); code = 1; }
                Dispatcher.Invoke(() => Shutdown(code));
            });
            return;
        }
        // --pagina "Nome": apre direttamente una sezione (utile per provare la grafica).
        var w = new MainWindow(e.Args.Length == 2 && e.Args[0] == "--pagina" ? e.Args[1] : null);
        w.Show();

        // --prova-messaggi: mostra le finestre di messaggio una dopo l'altra. Non cambia niente nel PC.
        if (e.Args.Length == 1 && e.Args[0] == "--prova-messaggi")
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
            {
                Dialog.Show(w, "Punto di ripristino creato", "«Quieto - prima delle modifiche» (numero 42)\n\nSe qualcosa va storto, puoi tornare a questo momento.", DialogKind.Success);
                Dialog.Ask(w, "Annulla tutto", "Rimetto com'erano 3 impostazioni, dall'ultima alla prima.", "Annulla tutto", "Lascia così");
                Dialog.Ask(w, "Processore sempre pronto", "Il processore resta al massimo anche quando non serve: scalda di più.", "Applica", "Annulla", DialogKind.Warning);
                Dialog.Show(w, "Aggiornamento non riuscito", "Esempio di errore: GitHub non risponde.", DialogKind.Error);
                Dialog.ShowText(w, "Modalità prova – esempio", "▶ Creerei un punto di ripristino di Windows\n▶ Cambierei una chiave del registro");
            });
    }
}



