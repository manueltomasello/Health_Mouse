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

Il prototipo registra i mouse tramite Windows Raw Input con `RIDEV_INPUTSINK`, analizza i delta relativi e trasferisce i movimenti filtrati con `SendInput`. Gli output del programma hanno un `dwExtraInfo` dedicato, quindi possono essere riconosciuti e ignorati quando ricevuti dal proprio lettore Raw Input.

### Limite importante

Raw Input non costituisce un sistema di blocco dell'input originale. Windows può continuare ad applicare il movimento fisico mentre l'applicazione invia il movimento filtrato, causando potenzialmente un doppio effetto. Inoltre un hook utente di basso livello non garantisce la soppressione dei movimenti del mouse.

Una soppressione affidabile richiede una soluzione driver-level, come un filtro mouse HID, o una modifica documentata del percorso di acquisizione/supporto hardware. Questa implementazione non installa né richiede un driver firmato.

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

- Nessuna soppressione kernel-level dell'input originale.
- Il rilascio della soluzione non installa un certificato/driver HID.
- La calibrazione stima parametri operativi e non formula diagnosi mediche.
- Logging tecnico non ancora esposto come file dedicato.

Questi limiti sono intenzionali: il progetto privilegia un comportamento testabile e sicuro, senza fingere che `SendInput` possa sostituire un sistema di intercezione mouse affidabile.
