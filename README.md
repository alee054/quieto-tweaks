# Quieto

App personale per Windows 11. Rende Windows più leggero e riservato. Ogni modifica si può annullare.
Scritta da zero: nome, icona, grafica, testi e codice sono originali. Da EXM Tweaks ho preso solo l'idea di *cosa* fare, non codice né grafica.

## Scaricare
Vai su **Releases** (a destra nella pagina GitHub) e scarica `Quieto.exe`. È un file unico: non serve installarlo.
Mettilo in una cartella tua (per esempio Documenti\Quieto), così può aggiornarsi da solo.

## Aggiornamenti
- All'avvio Quieto guarda l'ultima release pubblica di questa repository. Non invia dati del PC.
- Se c'è una versione nuova compare un riquadro nella barra a sinistra: **Aggiorna ora**.
- Prima di sostituirsi controlla l'impronta SHA-256 (`Quieto.exe.sha256` nella release). Se non corrisponde, non aggiorna.
- Clic sul numero di versione in alto a sinistra: controlla subito.
- Per pubblicare una versione nuova: alza `<Version>` in `Quieto.csproj` e lancia `tools/pubblica-release.ps1 -Note "cosa è cambiato"`.

## Tecnologia: C# + WPF (.NET 8)
- È il modo "di casa" per fare app Windows: legge il registro, i servizi e l'alimentazione senza trucchi.
- L'app è piccola (pochi MB) e parte subito. Electron (quello di EXM) pesa oltre 200 MB.

## Come è fatta
| File | Cosa fa |
|---|---|
| `Core/Catalog.cs` | Elenco dei 98 tweak (impostazioni, app da rimuovere e, nella sezione «Avanzate», protezioni da spegnere a rischio alto) |
| `Core/Ops2.cs` | Operazioni su più chiavi (dispositivi, logger), protezioni di sistema e TCP |
| `Core/Actions.cs` | 16 azioni una tantum: pulizia e riparazione della rete |
| `Core/Ops.cs` | Le modifiche elementari: registro, alimentazione, attività pianificate, app, scheda di rete. Ognuna sa leggere, salvare l'originale, applicare, rimettere |
| `Core/Engine.cs` | Stato salvato, registro modifiche, modalità prova, richiesta dei permessi |
| `Core/Worker.cs` | Esegue i lavori. Crea il punto di ripristino |
| `MainWindow.xaml` | Interfaccia |

## Sicurezza
- **Parte senza permessi.** Windows chiede l'amministratore solo per le modifiche di sistema. In quel caso Quieto avvia una sua copia con `--worker`, che accetta solo ID del catalogo e non esegue mai comandi presi da un file.
- **Punto di ripristino** prima del primo tweak di ogni sessione. Se non viene creato (e Quieto controlla che esista davvero), non cambia niente.
- **Valore originale salvato** prima di ogni modifica in `%LOCALAPPDATA%\Quieto\stato.json`.
- Se una modifica fallisce a metà, le parti già cambiate vengono rimesse subito.
- **Registro** di tutto in `%LOCALAPPDATA%\Quieto\registro.log`.
- **Modalità prova accesa all'avvio**: Applica e Annulla mostrano solo cosa cambierebbero.
- Non tocca: Defender, Windows Update, firewall, protezioni della CPU e del kernel, UAC, Edge (solo regole privacy), Microsoft Store, BIOS.

## Compilare
```powershell
dotnet build -c Release
```
L'eseguibile finisce in `bin\Release\net8.0-windows\win-x64\Quieto.exe`.

`Quieto.exe --check` controlla la coerenza del catalogo senza leggere né toccare il sistema.

## Guida BIOS (sola lettura)
La pagina «Guida BIOS» spiega le impostazioni del BIOS che hanno senso su una scheda AM4 (Ryzen 5000), divise in
Consigliate, Facoltative, «Lascia come sono» e «Non toccare». Quieto non cambia mai il BIOS: legge solo da Windows
(WMI) scheda madre, versione del BIOS, velocità della RAM e scheda video, per dire se il profilo della RAM è già attivo.
I percorsi dei menu sono quelli tipici dei BIOS ASUS e possono cambiare un po' da una versione all'altra.

## Test nella macchina virtuale
Rapporti in `test/rapporto-giro1.md` e `test/rapporto.md`. Il test automatico (`Quieto.exe --selftest <rapporto>`)
parte solo se esiste `C:\QuietoTestVM.txt`, cioè solo nella VM di prova.

## Avvio automatico, RAM e servizi
- «Avvio automatico»: spegne o riaccende i programmi che partono con Windows usando le chiavi StartupApproved
  (lo stesso interruttore di Gestione attività). Salva il valore originale; «Annulla» e «Annulla tutto» lo rimettono.
  Le voci della Sicurezza di Windows sono protette. Le voci «per tutti gli utenti» chiedono l'amministratore.
- «Cosa usa la RAM»: solo lettura, processi raggruppati per programma. Non chiude niente.
- «Servizi in background»: alcuni servizi da Automatico a Manuale (mai Disattivato). Test VM: test/rapporto-avvio.md, test/rapporto-servizi.md.
