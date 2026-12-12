# Guida VM - Test del driver Mouse Stabilizer

Questa procedura serve a testare il filtro HID solo in una macchina virtuale isolata. Non installare il driver sulla macchina reale finché tutti i test passano.

## 1. Requisiti della VM

Usa Windows 11 x64 in Hyper-V, VMware o VirtualBox.

Prima di iniziare:

- Crea uno snapshot VM chiamato `Prima del driver`.
- Abilita la rete o un disco condiviso solo per trasferire i file generati.
- Non usare periferiche fisiche critiche nella VM.
- Conferma che il sistema sia in modalità test signing.
- Usa un mouse virtuale o USB dedicato alla VM.

## 2. Software da installare nella VM

Nella VM installa:

1. Visual Studio Community 2022.
2. Nel Workload Installer seleziona:
   - `Desktop development with C++`
   - `MSVC v143`
   - `Windows 11 SDK (26100)`
3. Installa il Windows Driver Kit 26100.
4. Riavvia la VM dopo Visual Studio e WDK.

Comando PowerShell alternativo:

```powershell
winget install --id Microsoft.VisualStudio.2022.Community --exact --source winget
winget install --id Microsoft.WindowsWDK.10.0.26100 --exact --source winget
```

Nel primo setup Visual Studio aggiungi manualmente:

- Desktop development with C++
- MSVC v143 - VS 2022 C++ x64/x86 build tools
- Windows 11 SDK (10.0.26100.0)

## 3. Abilitare test signing

Apri PowerShell come amministratore:

```powershell
bcdedit /set testsigning on
shutdown /r /t 0
```

Dopo il riavvio, verifica:

```powershell
bcdedit /enum
```

Deve essere visibile `testsigning Yes`.

Attenzione: test signing è destinato solo al laboratorio. Non lasciare test signing attivo su una macchina di produzione.

## 4. Copiare il progetto nella VM

Copia nella VM questa cartella:

```text
C:\Utente\Desktop\Health_Mouse\drivers\MouseStabilizer.Filter
```

Apri Visual Studio 2022.

Apri il progetto:

```text
MouseStabilizer.Filter.vcxproj
```

Se richiesto, conferma il retargeting verso Windows 11 26100.

## 5. Prima build pass-through

Prima dell'installazione, il driver deve solo inoltrare i dati HID senza modificarli.

PowerShell nella cartella del progetto:

```powershell
& 'C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\amd64\MSBuild.exe' .\MouseStabilizer.Filter.vcxproj /t:Build /p:Configuration=Debug /p:Platform=x64 /m
```

Se Visual Studio Community è stato installato, usa anche:

```powershell
& 'C:\Program Files (x86)\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\amd64\MSBuild.exe' .\MouseStabilizer.Filter.vcxproj /t:Build /p:Configuration=Debug /p:Platform=x64 /m
```

Il build è riuscito solo se vengono generati:

```text
MouseStabilizer.Filter.sys
MouseStabilizer.Filter.inf
MouseStabilizer.Filter.cat
```

Non procedere se il build presenta errori.

## 6. Fase pass-through

Fase iniziale obbligatoria:

- Il driver non modifica X, Y, clic o rotellina.
- Il puntatore deve comportarsi normalmente.
- Clic sinistro, destro e centrale devono restare invariati.
- La rotellina deve restare invariata.
- Lo scollegamento e il riavvio devono riportare il normale comportamento.

Questa fase serve solo a verificare che il driver non destabilizzi la stack HID.

## 7. Istanza di test

In PowerShell amministratore:

```powershell
devcon.exe status *MouseStabilizer*
```

Se `devcon.exe` non è disponibile, installa Windows Device Console dagli strumenti WDK oppure usa il Device Manager.

Prima dell'installazione controlla:

- Il file INF indica correttamente il nome del servizio.
- Il percorso del `.sys` coincide con la build.
- Il driver è stato compilato per x64.
- La firma test è stata generata dal WDK.

## 8. Criteri di successo pass-through

Non procedere alla stabilizzazione se uno di questi punti fallisce:

- Mouse assente o bloccato.
- Clic o rotellina modificati.
- Blue screen, hang o device disconnection.
- Errore durante driver unload.
- Movimento del cursore diverso dal normale.
- Installazione o rimozione richiede un riavvio non previsto.

## 9. Test del filtraggio X/Y

Solo dopo aver superato il pass-through:

1. Attiva la modifica X/Y nel codice.
2. Aumenta progressivamente la dead zone.
3. Test fermo: nessun movimento residuo.
4. Test lento: movimento continuo riconosciuto.
5. Test lineare orizzontale e verticale.
6. Test diagonale.
7. Test rapida alternanza direzionale.
8. Test tremore sovrapposto al movimento.
9. Verifica arresto immediato con OFF.
10. Verifica che uninstall o driver disable riportino l'input originale.

## 10. Controllo emergenza

Deve essere possibile disattivare il filtro da:

- app WPF;
- hotkey `Ctrl+Alt+F9`;
- disattivazione del servizio/dispositivo;
- arresto dell'applicazione.

Se il filtro non può essere disattivato immediatamente, non procedere alla macchina reale.

## 11. Rollback VM

Se qualcosa non funziona:

1. Ripristina lo snapshot `Prima del driver`.
2. Riavvia la VM.
3. Verifica che il mouse funzioni normalmente.
4. Disabilita test signing solo dopo aver finito i test:

```powershell
bcdedit /set testsigning off
shutdown /r /t 0
```

## 12. Passaggio alla macchina reale

La VM non è sufficiente per un rilascio pubblico, ma è il primo gate responsabile.

Prima dell'installazione reale servono:

- firma EV del certificato driver;
- firma catalogo Microsoft attestation;
- test su più mouse e frequenze di polling;
- HLK/WHLK o hardware lab kit dove applicabile;
- test di certificato, uninstall, reboot e crash recovery;
- backup del sistema e punto di ripristino.

## Regola di sicurezza

Non usare il progetto driver presente finché non supera il pass-through in VM. Il progetto attuale è solo una base di infrastruttura e non è stato progettato né testato per l'installazione sul sistema reale.
