# SimPedals – Windows Control Center

Windows-Desktopanwendung (C# / .NET 8 / WPF / MVVM) für selbstgebaute Simracing-Pedale mit **ESP32-C3 SuperMini**:

- Gas: 49E-Hall-Sensor, Kupplung: 49E-Hall-Sensor (optional), Bremse: Loadcell mit HX711
- drei Vibrationsmotoren (Bremse/ABS, Gas/TC, Kupplung/Schleifpunkt)
- Kommunikation per USB-Serial, JSON, eine Nachricht pro Zeile, 115200 Baud, 50 Hz Telemetrie
- virtueller Gamecontroller (Gas → X, Bremse → Y, Kupplung → Z), austauschbares Backend (zuerst vJoy)
- Spiel-Telemetrie für Assetto Corsa Competizione und Assetto Corsa

> **Ehrlicher Stand:** Der Code wurde in einer Linux-Umgebung ohne WPF und ohne Hardware geschrieben.
> Kern (`SimPedals.Core`) und ViewModels kompilieren und sind mit 100 Testfällen geprüft.
> Die WPF-Oberfläche, vJoy, die winmm-Rückmeldung und die Spiel-Offsets wurden **nicht** auf einem echten Windows-Rechner
> ausgeführt. Offene Punkte stehen am Ende dieser Datei. Bitte beim ersten Start gegenprüfen und Fehler melden.

## Installation (einfach)

**Variante A – fertiges Paket (empfohlen, kein .NET nötig):**

1. Auf GitHub unter *Actions → Build → neuester Lauf → Artifacts* (oder unter *Releases*, sobald ein Release-Tag `v*` existiert) die Datei **`SimPedals-win-x64.zip`** herunterladen.
2. ZIP komplett entpacken.
3. **`Install.bat`** doppelklicken. Das Skript kopiert die App nach `%LOCALAPPDATA%\Programs\SimPedals`, legt Verknüpfungen auf dem Desktop und im Startmenü an, weist auf vJoy hin (falls es fehlt) und startet das Programm.
4. Entfernen: `Uninstall.bat` aus dem Installationsordner. Einstellungen und Profile bleiben auf Wunsch erhalten.

Ohne Installation geht es auch: im entpackten Ordner direkt `SimPedals.exe` starten.

**Variante B – aus dem Quellcode:** Repository herunterladen und **`Install-aus-Quellcode.bat`** doppelklicken. Das Skript installiert bei Bedarf das .NET-8-SDK über `winget`, baut die App und ruft danach die Installation auf.

Danach nur noch manuell: vJoy installieren und konfigurieren, COM-Port bzw. Einstellungen in der App wählen (siehe unten).

> Das Paket wird vom GitHub-Workflow `.github/workflows/build.yml` auf einem Windows-Server gebaut (Build, Tests, Publish). Ob dieser Workflow bereits erfolgreich durchgelaufen ist, siehe den *Actions*-Tab. Die Skripte wurden nicht auf einem echten Windows-System ausgeführt.

## Betriebsstunden und Statistik (ab 1.4.0)

Die Seite **Statistik** zeigt Werte für diese Sitzung, heute und gesamt:

- **Betriebsstunden** (ESP32 verbunden, Daten aktuell), aktive Zeit (Pedal betätigt, plus 5 s Nachlauf), Zeit mit Spieltelemetrie, Programmlaufzeit
- **Pedale:** Betätigungen (über 10 %, danach unter 5 %), je aktive Stunde, Vollausschläge (ab 95 %), Zeit getreten, Pedalweg in Vollhüben, mittlerer Spitzenwert und Verteilung, höchste Bremskraft (nur mit kalibrierter Loadcell)
- **Motoren:** Laufzeit, auf Volllast umgerechnete Laufzeit, mittlere und höchste Stärke, Effekte, längster Effekt; Zähler je Motor nach einem Tausch zurücksetzbar
- ABS-/TC-Eingriffe, Gangwechsel, Verbindungen und Abbrüche
- Verlauf der letzten 14 Tage, CSV-Export (gespeichert werden 90 Tage)

Gezählt wird nur, solange SimPedals läuft (auch im Systemtray). Gespeichert wird alle 30 s und beim Beenden in `%APPDATA%\SimPedals\statistics.json`.

## Voraussetzungen

| Was | Version / Hinweis |
|---|---|
| Windows | 10 oder 11, 64 Bit |
| .NET 8 SDK | nur zum Bauen aus dem Quellcode; das fertige Paket bringt die Laufzeit mit (self-contained) |
| ESP32-Firmware | muss das Protokoll aus [docs/PROTOCOL.md](docs/PROTOCOL.md) sprechen (**nicht Teil dieses Repos**) |
| USB-Treiber | ESP32-C3 meldet sich meist als USB-JTAG/Serial (CDC) und braucht unter Windows 10/11 normalerweise keinen Zusatztreiber. Bei Boards mit CP210x- oder CH340-Chip den Hersteller-Treiber installieren. |
| vJoy | siehe unten |

### vJoy-Treiber (Gamecontroller-Backend)

Die Anwendung nutzt die Funktionen der `vJoyInterface.dll` (vJoyEnabled, GetVJDStatus, AcquireVJD, RelinquishVJD, ResetVJD, GetVJDAxisExist, GetVJDAxisMax, SetAxis).

Zur Kompatibilität (Stand der Recherche, nicht selbst auf Hardware geprüft):

- Das ursprüngliche vJoy 2.1.8 ist unter Windows 10/11 mit aktivierter Treibersignatur-Prüfung problematisch.
- Die Version 2.2.1 aus dem Original-Repository läuft laut Berichten unter Windows 11 nicht zuverlässig.
- Es gibt signierte Forks: **BrunnerInnovation vJoy 2.2.2.0** und **jshafer817 vJoy 2.1.9.1**. Beide sind die empfohlenen Kandidaten. Die Release-Seite des Brunner-Forks war zum Zeitpunkt der Recherche leer, bitte aktuelle Releases prüfen.

Einrichtung:

1. vJoy installieren und neu starten.
2. `vJoyConf` starten, **Gerät 1** aktivieren, Achsen **X, Y, Z** einschalten (mindestens), Buttons beliebig.
3. In der App unter *Gamecontroller* das Gerät wählen. Der Status wird im Dashboard angezeigt.

Die DLL wird gesucht über die Umgebungsvariable `VJOY_DLL`, im Programmordner und unter `C:\Program Files\vJoy\x64`.
Falls vJoy bei dir nicht zuverlässig läuft: Das Backend ist über `IGameController` austauschbar (z. B. ViGEm/Virtual-HID); ein zweites Backend ist noch nicht implementiert.

## Bauen und starten

```powershell
git clone https://github.com/raa251/SimPedals.git
cd SimPedals
dotnet restore
dotnet build -c Release
dotnet run --project src/SimPedals.App
dotnet test
```

Projekte:

| Projekt | Inhalt |
|---|---|
| `src/SimPedals.Core` | `net8.0`, ohne WPF: Serial, Kalibrierung, Controller, Haptik, Telemetrie, Profile, Einstellungen, Logging, Lokalisierung |
| `src/SimPedals.App` | `net8.0-windows`, WPF-Oberfläche, ViewModels (WPF-frei) |
| `tests/SimPedals.Tests` | xUnit-Tests des Kerns und der Lokalisierung |

Einzige NuGet-Abhängigkeit der App: `System.IO.Ports 8.0.0` (im Core). Tests: xunit 2.9.2.

Daten liegen in `%APPDATA%\SimPedals` (`settings.json`, `profiles\*.json`, `logs\`).

## ESP32 verbinden

1. ESP32 per USB anschließen. Unter *Einstellungen → COM-Port* steht standardmäßig `auto`: die App fragt die COM-Ports mit `{"cmd":"ping"}` ab und nimmt den, der als SimPedals-Firmware antwortet.
2. Alternativ den Port fest wählen und *Übernehmen* drücken.
3. Das Dashboard zeigt Verbindung, Port, Datenrate und HX711-Status.
4. Bei Verbindungsverlust (1,5 s ohne Daten oder Port weg) werden alle Motoren abgeschaltet und es wird automatisch neu verbunden.
5. Etwa alle 100 ms wird ein Motorbefehl gesendet, damit der Sicherheits-Timeout der Firmware nicht auslöst.

## Bedienung in Kürze

1. **Kalibrierung**: pro Pedal *Assistent starten* → loslassen → *Weiter* → durchdrücken → *Weiter* → *Übernehmen*. Danach Deadzones, Sättigung, Kennlinie einstellen und live prüfen. Bremse: *Tara*, optional Loadcell mit bekanntem Gewicht (Counts pro kg). Die Bremse arbeitet auch **ohne** kg-Kalibrierung als Achse.
2. **Gamecontroller**: Achsentest und die Anzeige „Das sieht Windows“ nutzen, um zu prüfen, dass Achsen ankommen.
3. **Vibrationsmotoren**: jeden Motor mit *Test* prüfen. Die Kupplung kann ohne Spiel über den Schleifpunkt getestet werden.
4. **Telemetrie**: ABS/TC-Effekte gibt es nur mit echten Spieldaten. Ohne Telemetrie funktionieren Gas, Bremse und Kupplung weiter.
5. **Profile**: Anlegen, Kopieren, Umbenennen, Löschen, Import/Export, optional automatische Auswahl je Spiel.

Pedale im Spiel zuweisen: [docs/ASSIGNMENT.md](docs/ASSIGNMENT.md).

## Autostart und Systemtray

Unter *Einstellungen* (danach *Übernehmen*):

- **Mit Windows starten**: Start bei der Anmeldung.
- **Im Hintergrund starten**: nur das Tray-Symbol, kein Fenster.
- **Beim Schließen in den Systemtray** (Standard: an): Das X blendet das Fenster nur aus, Pedale und Motoren laufen weiter. Beenden per Rechtsklick auf das Tray-Symbol.

## Scope / Aufzeichnung

Alle Signale werden ab Programmstart laufend im Speicher aufgezeichnet (Standard 10 Minuten, wählbar 5 bis 60), auch wenn eine andere Seite offen ist. Jedes Signal hat ein eigenes Diagramm, alle teilen sich eine Zeitachse.

| Aktion | Bedienung |
|---|---|
| Anhalten / weiter live | Schaltfläche *Halt* oder Leertaste. Die Aufzeichnung läuft im Hintergrund weiter. |
| Zoomen | Mausrad, *Zoom +/−*, *1 s / 10 s / 1 min / Alles* |
| Verschieben | Ziehen oder Pfeiltasten; Umschalt+Mausrad scrollt durch die Diagramme |
| Messen | Klick = Punkt A, Rechtsklick = Punkt B: Δt, Differenz je Signal, Statistik A bis B (min, max, Mittel, Spitze-Spitze, σ) |
| Markieren | *Markierung setzen* oder Taste M |
| Fehler einfangen | *Bei Fehler automatisch anhalten*: hält 2 s nach Verbindungsverlust, Datenlücke (>100 ms), HX711-Ausfall, Signalspitze oder Telemetrieausfall |
| Sichern | CSV-Export (Ausschnitt oder alles, mit Excel lesbar) und erneutes Laden |

Zum Eingrenzen von Störungen *Rohwert*, *kalibriert* (vor Glättung und Spitzenfilter) und *Ausgang* desselben Pedals zusammen einblenden. Die Diagnose-Signale *Datenalter*, *Paketabstand* und *Datenrate* zeigen Probleme der USB-Verbindung.

## Sicherheit

- Verbindungsverlust → alle Motoren aus, `stop` wird gesendet.
- Globale Maximalstärke für alle Motoren, Hauptschalter, Test-Abbruch.
- Keine Telemetrie-Effekte aus fehlenden oder veralteten Daten; Telemetrie-Daten werden nur im Zustand „Receiving“ ausgewertet.
- Kupplung nicht angeschlossen → Achse wird nicht geschrieben, Motor aus, Gas und Bremse laufen weiter.
- Ungültige Kalibrierungen (Min/Max zu nah, Werte außerhalb des Bereichs) werden abgelehnt; ein ungültiger Zustand ergibt Achsenwert 0.
- Fehlerhafte oder unvollständige JSON-Zeilen werden gezählt und verworfen, nie als Ausnahme durchgereicht.

## Fehlerbehebung

| Problem | Ursache / Lösung |
|---|---|
| ESP32 wird nicht gefunden | Anderes USB-Kabel (Datenkabel!), Gerätemanager prüfen, Port fest wählen, Firmware muss auf `ping` antworten. Port nicht gleichzeitig im Serial-Monitor offen halten. |
| „Verbindung verloren“ | Kabel/USB-Hub, Firmware hängt, Baudrate muss 115200 sein. |
| Gamecontroller „Problem“ | vJoy nicht installiert/aktiv, Gerät 1 nicht konfiguriert, Achsen fehlen, Gerät von anderem Programm belegt. Siehe Meldung auf der Controller-Seite. |
| Windows zeigt keine Bewegung | In `joy.cpl` das vJoy-Gerät öffnen; Achsentest auf der Controller-Seite einschalten. |
| HX711 „nicht bereit“ | Verkabelung (DT/SCK, Versorgung) prüfen; Bremse liefert dann keine Werte. |
| Kupplung „nicht angeschlossen“ | Gewolltes Verhalten, wenn kein Sensor erkannt wird. Prüfen, ob „Kupplung verwenden“ aktiv ist. |
| Keine ABS/TC-Vibration | Telemetrie-Status prüfen (muss „wird empfangen“ sein); Spiel muss laufen; siehe [docs/TELEMETRY.md](docs/TELEMETRY.md). |
| Protokoll | *Einstellungen → Fehlerprotokoll* oder Ordner `%APPDATA%\SimPedals\logs`. |

## Offene Punkte (nicht verifiziert)

- WPF-Oberfläche: nie gebaut oder gestartet; XAML ist nur auf Wohlgeformtheit geprüft.
- vJoy-P/Invoke und winmm-Rückmeldung (`joyGetPosEx`): nicht auf Hardware getestet.
- ACC/AC-Speicher-Offsets und das AC-UDP-Layout: aus Dokumentation/Community-Wrappern abgeleitet, nicht gegen ein laufendes Spiel geprüft. Siehe [docs/TELEMETRY.md](docs/TELEMETRY.md).
- ESP32-Firmware: nicht Teil des Repositories; das Protokoll folgt der Projektbeschreibung.
- Meldungen aus dem Kern (z. B. vJoy-Statustexte) sind nur Deutsch.
- SimHub-Anbindung ist nur geplant: [docs/SIMHUB.md](docs/SIMHUB.md).
- Die xUnit-Tests konnten in der Entwicklungsumgebung nur über einen kleinen Ersatz-Runner ausgeführt werden (NuGet war blockiert). Bitte einmal `dotnet test` laufen lassen.
