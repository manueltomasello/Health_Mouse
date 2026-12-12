# Mouse Stabilizer

Mouse Stabilizer è un prototipo desktop Windows in C#/.NET 10 WPF per acquisire i movimenti relativi del mouse, filtrare oscillazioni involontarie e inviare movimento stabilizzato tramite `SendInput`.

## Compilazione

Prerequisito: Windows 10/11, SDK .NET 10.0.404 o successivo compatibile.

```powershell
cd c:\Users\manue\Desktop\Health_Mouse
dotnet restore MouseStabilizer.sln
dotnet build MouseStabilizer.sln -c Release
dotnet test tests\MouseStabilizer.Tests\MouseStabilizer.Tests.csproj -c Release
dotnet run --project src\MouseStabilizer.App\MouseStabilizer.App.csproj
```

## Struttura

- `src/MouseStabilizer.Core`: modelli, configurazione, interfacce e Motion Filter Engine.
- `src/MouseStabilizer.Windows`: Raw Input, `SendInput`, hotkey globale.
- `src/MouseStabilizer.App`: WPF, viewmodel, calibrazione e visualizzazione live.
- `tests/MouseStabilizer.Tests`: test xUnit del motore.

## Impostazioni

Le impostazioni vengono salvate automaticamente in:

```text
%APPDATA%\MouseStabilizer\settings.json
```

Il progetto prevede un profilo iniziale persistente, caricato all'avvio e ripristinabile dalla UI.

## Scorciatoia

`Ctrl+Alt+F9` disattiva immediatamente il filtro. Il movimento torna quindi alla normale gestione Windows.

## Strategia di input

1. **Intercettazione** (`MouseStabilizer.Windows/Hooks/LowLevelMouseInterceptor.cs`): un hook `WH_MOUSE_LL` blocca il movimento fisico prima che arrivi a Windows (il callback restituisce 1). Click e rotella passano invariati.
2. **Filtro** (`MouseStabilizer.Core/Algorithms/TremorSuppressionFilter.cs`): lavora sulla posizione virtuale della mano e separa le componenti per frequenza:
   - velocità d'intenzione = spostamento netto su una finestra lunga **un periodo di tremore** (annulla l'oscillazione a 4-6 Hz, lascia passare subito lo spostamento in una direzione);
   - passa-basso del 2° ordine con taglio adattivo: basso quando si mira (tremore soppresso), più alto quando il braccio si sposta davvero (poco ritardo);
   - blocco del cursore da fermo con isteresi e congelamento di 150 ms al click;
   - stima online di frequenza e ampiezza del tremore.
3. **Uscita**: un thread a 250 Hz posiziona il cursore sulla posizione filtrata con `SetCursorPos`.

Raw Input resta attivo solo per diagnostica e calibrazione.

### Sicurezza

- Se il thread di uscita si blocca per più di 250 ms, l'hook lascia passare il movimento normale.
- `Ctrl+Alt+F9`, la chiusura dell'app o un crash rimuovono l'hook: il mouse torna subito normale.
- Gli eventi iniettati (desktop remoto, tastiere virtuali, altri software) non vengono toccati.

### Limiti

- Un processo non elevato non intercetta il mouse sopra finestre eseguite come amministratore: lì il tremore passa. Per coprirle, avviare l'app come amministratore o firmarla con `uiAccess`.
- Giochi e software CAD che leggono il mouse in Raw Input vedono il movimento grezzo. Per questi casi serve il filtro HID in `drivers/`.
- La simulazione di riferimento è in `tools/tremor_sim.py` (grafico in `tools/simulazione_filtro.png`).

## Funzionalità presenti

- Dead zone configurabile con accumulo temporaneo.
- Filtri temporale/esponenziale e direzionale.
- Isteresi e stato adattivo.
- Regolazione stabilizzazione, tremore, velocità e precisione.
- Calibrazione guidata in tre fasi.
- Indicazione in tempo reale.
- Hotkey globale di emergenza.
- Configurazione JSON atomica.
- Test xUnit per fermo, tremore, direzioni, precisione e adattività.

## Limiti residui

- Soppressione in user mode (hook LL), non kernel-level: vedi Limiti.
- Il rilascio della soluzione non installa un certificato/driver HID.
- La calibrazione stima parametri operativi e non formula diagnosi mediche.
- Logging tecnico non ancora esposto come file dedicato.

Questi limiti sono intenzionali: il progetto privilegia un comportamento testabile e sicuro, senza fingere che `SendInput` possa sostituire un sistema di intercezione mouse affidabile.

## Filtro anti-discinesia

La discinesia indotta da levodopa (movimenti coreici, irregolari, 1-3 Hz) si sovrappone in frequenza ai movimenti volontari, quindi non può essere sottratta come il tremore. Il filtro valuta invece la **coerenza della direzione** del movimento (stile *Angle Mouse*, Wobbrock et al., 2009): quando la direzione cambia di continuo il cursore rallenta, mentre nei movimenti dritti verso un bersaglio resta veloce. La simulazione a ciclo chiuso è in `tools/dyskinesia_sim.py`.

## Avvertenze

Mouse Stabilizer è un ausilio software sperimentale per l'uso del computer. **Non è un dispositivo medico**, non fa diagnosi e non sostituisce la valutazione e la terapia del neurologo.

Le registrazioni create con "Registra movimenti" possono contenere dati sanitari di una persona: non pubblicarle senza consenso (sono escluse dal repository tramite `.gitignore`).

## Licenza

Copyright (C) 2026 Manuel Tomasello

Questo programma è software libero, distribuito secondo i termini della **GNU General Public License versione 3 o successiva** (`GPL-3.0-or-later`). Il testo completo è nel file `LICENSE`. Il programma è distribuito SENZA ALCUNA GARANZIA.

