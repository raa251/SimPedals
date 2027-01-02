namespace SimPedals.Core.Localization;

/// <summary>Textliste: Schluessel | Deutsch | English (Zeilen mit # sind Kommentare).</summary>
internal static class LocTable
{
    public const string Raw = """
# --- Allgemein / Navigation ---
app.title | SimPedals Control Center | SimPedals Control Center
common.cancel | Abbrechen | Cancel
nav.dashboard | Dashboard | Dashboard
nav.calibration | Kalibrierung | Calibration
nav.motors | Vibrationsmotoren | Vibration motors
nav.telemetry | Telemetrie | Telemetry
nav.controller | Gamecontroller | Game controller
nav.profiles | Profile | Profiles
nav.settings | Einstellungen | Settings
profile.active | Profil: {0} | Profile: {0}

# --- Statusleiste / Dashboard ---
dash.status | Systemstatus | System status
chip.esp32 | ESP32 | ESP32
chip.port | COM-Port | COM port
chip.controller | Gamecontroller | Game controller
chip.hx711 | HX711 | HX711
chip.telemetry | Telemetrie | Telemetry
row.rate | Datenrate | Data rate
row.profile | Aktives Profil | Active profile
row.game | Aktuelles Spiel | Current game
row.telemetry | Telemetrie-Status | Telemetry status
row.parseErrors | Ungueltige Nachrichten | Invalid messages
conn.connected | Verbunden | Connected
conn.searching | Suche ESP32 ... | Searching for ESP32 ...
conn.lost | Verbindung verloren | Connection lost
conn.disconnected | Getrennt | Disconnected
ctrl.notConnected | Nicht verbunden | Not connected
ctrl.problem | Problem | Problem
hx.ready | Bereit | Ready
hx.readySlow | Bereit (10 Hz) | Ready (10 Hz)
hx.notReady | Nicht bereit | Not ready
gauge.gas | GAS | THROTTLE
gauge.brake | BREMSE | BRAKE
gauge.clutch | KUPPLUNG | CLUTCH
gauge.raw | Rohwert {0} | Raw {0}
gauge.range | Bereich {0} bis {1} | Range {0} to {1}
gauge.noData | Keine Daten | No data
gauge.notCalibrated | nicht in kg kalibriert | not calibrated to kg
gauge.force | {0} kg | {0} kg
gauge.rawLoadcell | Loadcell-Rohwert {0} | Loadcell raw {0}
gauge.connected | Angeschlossen | Connected
gauge.notConnected | Nicht angeschlossen | Not connected
gauge.unavailable | Nicht verfuegbar | Unavailable
gauge.disabledInProfile | Im Profil deaktiviert | Disabled in profile

# --- Hinweise ---
warn.noDevice | ESP32 nicht verbunden | ESP32 not connected
warn.noData | Keine Pedaldaten vom ESP32 | No pedal data from the ESP32
warn.hx711 | HX711 nicht bereit - Bremse liefert keine Werte | HX711 not ready - brake delivers no values
info.hx711Slow | HX711 laeuft mit niedriger Abtastrate (10 Hz) - Bremse funktioniert, 80 Hz reagieren schneller | HX711 runs at a low sample rate (10 Hz) - brake works, 80 Hz responds faster
info.noClutch | Kupplung nicht angeschlossen - Achse und Motor sind deaktiviert | Clutch not connected - axis and motor are disabled
warn.calibGas | Gas: Kalibrierung ungueltig | Throttle: invalid calibration
warn.calibBrake | Bremse: Kalibrierung ungueltig | Brake: invalid calibration
warn.calibClutch | Kupplung: Kalibrierung ungueltig | Clutch: invalid calibration
warn.controller | Gamecontroller-Problem | Game controller problem
warn.telemetry | Telemetriefehler | Telemetry error

# --- Kalibrierung ---
cal.live | Live | Live
cal.save | Speichern | Save
cal.saved | Gespeichert | Saved
cal.sendToDevice | An ESP32 senden | Send to ESP32
cal.loadFromDevice | Vom ESP32 laden | Load from ESP32
cal.sent | Konfiguration an den ESP32 gesendet | Configuration sent to the ESP32
cal.sendFailed | Senden fehlgeschlagen - ESP32 nicht verbunden | Sending failed - ESP32 not connected
cal.loaded | Konfiguration vom ESP32 geladen | Configuration loaded from the ESP32
cal.clutchEnabled | Kupplung verwenden | Use clutch
cal.wizard.start | Assistent starten | Start wizard
cal.wizard.capture | Weiter | Next
cal.wizard.apply | Uebernehmen | Apply
cal.wizard.cancel | Abbrechen | Cancel
cal.step.idle | Assistent nicht aktiv | Wizard not active
cal.step.release | Pedal vollstaendig loslassen, dann Weiter druecken. | Release the pedal completely, then press Next.
cal.step.capMin | Minimum wird erfasst - Pedal nicht bewegen ... | Capturing minimum - keep the pedal still ...
cal.step.press | Pedal vollstaendig durchdruecken, dann Weiter druecken. | Press the pedal fully, then press Next.
cal.step.capMax | Maximum wird erfasst - Pedal gedrueckt halten ... | Capturing maximum - hold the pedal down ...
cal.step.review | Erfassung abgeschlossen. Mit Uebernehmen speichern und danach live pruefen. | Capture finished. Apply to save, then check live.
cal.step.result | Min {0}, Max {1}. | Min {0}, max {1}.
cal.step.noData | Keine Daten vom ESP32 - Erfassung wartet. | No data from the ESP32 - capture is waiting.
cal.rawMin | Rohwert Minimum | Raw minimum
cal.rawMax | Rohwert Maximum | Raw maximum
cal.fromLive | Aktuellen Wert uebernehmen | Use current value
cal.deadStart | Deadzone Anfang | Deadzone start
cal.deadEnd | Deadzone Ende | Deadzone end
cal.saturation | Saettigung | Saturation
cal.sensitivity | Empfindlichkeit | Sensitivity
cal.invert | Achse invertieren | Invert axis
cal.curveEnable | Eigene Kennlinie verwenden | Use custom curve
cal.curve25 | Ausgang bei 25 % Weg | Output at 25 % travel
cal.curve50 | Ausgang bei 50 % Weg | Output at 50 % travel
cal.curve75 | Ausgang bei 75 % Weg | Output at 75 % travel
cal.curvePreview | Kennlinie (Eingang / Ausgang) | Curve (input / output)
cal.reset | Kalibrierung zuruecksetzen | Reset calibration
cal.lc.title | Bremse: Loadcell | Brake: load cell
cal.lc.hint | Die Bremse funktioniert auch ohne kg-Kalibrierung als Achse. Fuer die Kraftanzeige: Tara ausfuehren, dann mit bekanntem Gewicht kalibrieren. | The brake works as an axis without kg calibration. For force readout: tare, then calibrate with a known weight.
cal.lc.tare | Tara (HX711) | Tare (HX711)
cal.lc.tareSent | Tara gesendet | Tare sent
cal.lc.tareFailed | Tara fehlgeschlagen - ESP32 nicht verbunden | Tare failed - ESP32 not connected
cal.lc.known | Bekanntes Gewicht (kg) | Known weight (kg)
cal.lc.unloaded | Rohwert unbelastet | Raw value unloaded
cal.lc.loaded | Rohwert belastet | Raw value loaded
cal.lc.capture | Erfassen | Capture
cal.lc.counts | Counts pro kg | Counts per kg
cal.lc.compute | Berechnen | Compute
cal.lc.needBoth | Zuerst unbelasteten und belasteten Wert erfassen. | Capture the unloaded and the loaded value first.
cal.lc.invalid | Ungueltiger Wert. | Invalid value.
cal.lc.result | Ergebnis: {0} Counts pro kg | Result: {0} counts per kg

# --- Motoren ---
mot.master | Vibrationsmotoren aktiv (Hauptschalter) | Vibration motors enabled (master switch)
mot.stopTests | Tests stoppen | Stop tests
mot.globalMax | Globale Maximalstaerke | Global maximum
mot.safetyHint | Bei Verbindungsverlust werden alle Motoren abgeschaltet. Die globale Grenze gilt fuer jeden Motor. | All motors switch off when the connection is lost. The global limit applies to every motor.
mot.brake | Bremse - ABS | Brake - ABS
mot.gas | Gas - Traction Control | Throttle - traction control
mot.clutch | Kupplung - Schleifpunkt | Clutch - bite point
mot.enabled | Aktiv | Enabled
mot.test | Test | Test
mot.intensity | Intensitaet | Intensity
mot.min | Mindestintensitaet | Minimum intensity
mot.max | Maximale Intensitaet | Maximum intensity
mot.freq | Frequenz | Frequency
mot.response | Reaktionsstaerke | Response
mot.status.active | Vibriert | Vibrating
mot.status.idle | Bereit | Idle
mot.status.off | Ausgeschaltet | Switched off
mot.status.test | Test laeuft | Test running
mot.status.noDevice | ESP32 nicht verbunden | ESP32 not connected
mot.status.noClutch | Kupplung nicht angeschlossen | Clutch not connected
mot.brake.abs | ABS-Eingriff (nur mit Spiel-Telemetrie) | ABS activity (needs game telemetry)
mot.brake.absThreshold | ABS-Schwellenwert | ABS threshold
mot.brake.hard | Zusaetzlich bei starkem Bremsen | Also on hard braking
mot.brake.hardThreshold | Schwelle Bremsweg | Brake travel threshold
mot.brake.hardIntensity | Intensitaet bei starkem Bremsen | Hard braking intensity
mot.gas.tc | TC-Eingriff (nur mit Spiel-Telemetrie) | TC activity (needs game telemetry)
mot.gas.tcThreshold | TC-Schwellenwert | TC threshold
mot.gas.wheelspin | Wheelspin-Feedback | Wheelspin feedback
mot.gas.wheelspinThreshold | Wheelspin-Schwelle | Wheelspin threshold
mot.gas.wheelspinHint | Nur wirksam, wenn das Spiel Schlupfwerte liefert. Die Bedeutung der Werte ist nicht verifiziert. | Only effective if the game provides slip values. The meaning of the values is unverified.
mot.clutch.bite | Schleifpunkt (aus der gemessenen Kupplungsposition, ohne Spiel) | Bite point (from the measured clutch position, no game needed)
mot.clutch.bitePoint | Schleifpunkt | Bite point
mot.clutch.biteWidth | Breite des Schleifbereichs | Bite zone width
mot.clutch.hint | Mit Test-Taste und Pedalbewegung ohne Spiel pruefbar. | Can be tested without a game using the pedal.
mot.clutch.full | Vibration bei voll getretener Kupplung | Vibrate when clutch fully pressed
mot.clutch.fullThreshold | Schwelle voll getreten | Fully pressed threshold
mot.clutch.fullIntensity | Intensitaet voll getreten | Fully pressed intensity
mot.clutch.shift | Kurzer Impuls beim Schalten | Short pulse on gear change
mot.clutch.shiftMs | Impulsdauer | Pulse length

# --- Telemetrie ---
tel.noGame | Kein Spiel verbunden | No game connected
tel.detected | Spiel erkannt | Game detected
tel.receiving | Telemetrie wird empfangen | Receiving telemetry
tel.stale | Telemetrie veraltet | Telemetry stale
tel.error | Telemetriefehler | Telemetry error
tel.enable | Spiel-Telemetrie verwenden | Use game telemetry
tel.staleAfter | Als veraltet werten nach | Treat as stale after
tel.hint | Ohne Telemetrie funktionieren Gas, Bremse und Kupplung weiter. ABS- und TC-Effekte gibt es nur mit echten Spieldaten. | Without telemetry, throttle, brake and clutch keep working. ABS and TC effects only exist with real game data.
tel.values | Werte vom Spiel | Values from the game
tel.abs | ABS | ABS
tel.tc | TC | TC
tel.speed | Geschwindigkeit | Speed
tel.gas | Gas | Throttle
tel.brake | Bremse | Brake
tel.clutch | Kupplung | Clutch
tel.gear | Gang | Gear
tel.pressure | Bremsdruck | Brake pressure
tel.slip | Radschlupf | Wheel slip
tel.notProvided | nicht geliefert | not provided
tel.off | aus | off
tel.on | aktiv | active
tel.onStrength | aktiv ({0} %) | active ({0} %)

# --- Controller ---
ctl.mapping | Achsenzuordnung | Axis mapping
ctl.device | vJoy-Geraet Nr. | vJoy device no.
ctl.gas | Gas | Throttle
ctl.brake | Bremse | Brake
ctl.clutch | Kupplung | Clutch
ctl.mapInvalid | Jede Achse darf nur einmal vergeben werden. | Each axis can only be assigned once.
ctl.reconnect | Controller neu verbinden | Reconnect controller
ctl.openPanel | Windows-Gamecontroller oeffnen | Open Windows game controllers
ctl.test | Achsentest | Axis test
ctl.testHint | Der Test ueberschreibt kurzzeitig die Pedalwerte und endet automatisch. | The test briefly overrides the pedal values and ends automatically.
ctl.testActive | Test aktiv | Test active
ctl.sweep | Automatischer Durchlauf | Automatic sweep
ctl.written | An den Controller geschrieben | Written to the controller
ctl.notWritten | nicht geschrieben | not written
ctl.windowsSees | Das sieht Windows | What Windows sees
ctl.probe.ok | Windows erkennt das Geraet | Windows detects the device
ctl.probe.none | Windows meldet kein passendes Geraet | Windows reports no matching device
ctl.probeHint | Bewegen sich die Werte hier, sieht auch ein Spiel die Achsen. | If the values move here, a game will see the axes too.

# --- Profile ---
prof.activeTag | (aktiv) | (active)
prof.activate | Aktivieren | Activate
prof.new | Neues Profil | New profile
prof.copy | Kopieren | Copy
prof.rename | Umbenennen | Rename
prof.delete | Loeschen | Delete
prof.import | Importieren | Import
prof.export | Exportieren | Export
prof.name | Profilname | Profile name
prof.copySuffix | Kopie | copy
prof.renameFailed | Umbenennen nicht moeglich (Name leer oder schon vergeben). | Cannot rename (name empty or already used).
prof.deleteConfirm | Profil {0} wirklich loeschen? | Really delete profile {0}?
prof.deleteLast | Das letzte Profil kann nicht geloescht werden. | The last profile cannot be deleted.
prof.imported | Profil {0} importiert | Profile {0} imported
prof.exported | Profil exportiert | Profile exported
prof.auto | Automatische Auswahl | Automatic selection
prof.autoSelect | Profil automatisch passend zum erkannten Spiel waehlen | Select the profile matching the detected game automatically
prof.gameFor | Profil gehoert zu Spiel | Profile belongs to game
prof.autoHint | Pro Spiel kann nur ein Profil automatisch gewaehlt werden. | Only one profile per game can be selected automatically.

# --- Einstellungen ---
set.connection | Verbindung | Connection
set.port | COM-Port (auto = automatisch suchen) | COM port (auto = detect)
set.refreshPorts | Ports aktualisieren | Refresh ports
set.baud | Baudrate | Baud rate
set.firmware | Firmware-Version | Firmware version
set.autoConnect | Automatisch verbinden | Connect automatically
set.syncOnConnect | Konfiguration beim Verbinden an den ESP32 senden | Send configuration to the ESP32 on connect
set.connect | Verbinden | Connect
set.disconnect | Trennen | Disconnect
set.reconnect | Neu verbinden | Reconnect
set.general | Allgemein | General
set.language | Sprache | Language
set.backend | Gamecontroller-Backend | Game controller backend
set.controllerRate | Controller-Rate (Hz) | Controller rate (Hz)
set.telemetryHz | Telemetrie-Frequenz | Telemetry rate
set.dark | Dunkles Design | Dark theme
set.startWithWindows | Mit Windows starten | Start with Windows
set.startMinimized | Im Hintergrund starten | Start in background
set.closeToTray | Beim Schliessen in den Systemtray | Close to system tray
tray.open | Oeffnen | Open
tray.exit | Beenden | Exit
tray.hint | SimPedals laeuft im Hintergrund weiter. Beenden per Rechtsklick auf das Symbol. | SimPedals keeps running in the background. Right-click the icon to exit.
set.apply | Uebernehmen | Apply
set.applied | Einstellungen uebernommen | Settings applied
set.log | Fehlerprotokoll | Error log
set.openLogs | Protokollordner oeffnen | Open log folder
set.openData | Datenordner oeffnen | Open data folder
set.version | Version | Version

# --- Scope ---
nav.scope | Scope / Aufzeichnung | Scope / recording
scope.hold | ⏸ Halt | ⏸ Hold
scope.live | ▶ Live | ▶ Live
scope.stateLive | LIVE - Aufzeichnung laeuft | LIVE - recording
scope.stateHeld | ANGEHALTEN - Aufzeichnung laeuft im Hintergrund weiter | ON HOLD - recording continues in the background
scope.stateTrigger | ANGEHALTEN durch Ereignis: {0} | ON HOLD by event: {0}
scope.stateFile | Geladene Datei: {0} | Loaded file: {0}
scope.marker | Markierung setzen | Add marker
scope.trigger | Bei Fehler automatisch anhalten | Hold automatically on fault
scope.autoScale | Y automatisch | Auto Y
scope.laneHeight | Hoehe | Height
scope.zoomIn | Zoom + | Zoom +
scope.zoomOut | Zoom − | Zoom −
scope.all | Alles | All
scope.clear | Aufzeichnung loeschen | Clear recording
scope.clearConfirm | Die gesamte Aufzeichnung loeschen? | Delete the whole recording?
scope.export | Ausschnitt exportieren | Export range
scope.exportAll | Alles exportieren | Export all
scope.import | Datei laden | Load file
scope.csvName | CSV-Datei | CSV file
scope.history | Speicher (min) | Memory (min)
scope.fileError | Datei konnte nicht verarbeitet werden: {0} | Could not process file: {0}
scope.signals | Signale | Signals
scope.defaults | Standard | Default
scope.showAll | Alle | All
scope.hideAll | Keine | None
scope.events | Ereignisse | Events
scope.help | Mausrad = Zoom · Umschalt+Rad = scrollen · Ziehen = verschieben · Klick = Messpunkt A · Rechtsklick = B · Doppelklick = A/B loeschen · Leertaste = Halt · M = Markierung | Wheel = zoom · Shift+wheel = scroll · Drag = pan · Click = point A · Right click = B · Double click = clear A/B · Space = hold · M = marker
scope.noSignals | Keine Signale eingeblendet | No signals selected
scope.window | Fenster {0} | Window {0}
scope.statsAB | Statistik: A bis B | Statistics: A to B
scope.statsVisible | Statistik: sichtbarer Bereich | Statistics: visible range
scope.group.Input | Eingaenge (ESP32) | Inputs (ESP32)
scope.group.Calibrated | Kalibriert (vor Filter) | Calibrated (before filter)
scope.group.Output | Ausgang Gamecontroller | Game controller output
scope.group.Motor | Ausgang Motoren | Motor output
scope.group.Game | Spiel-Telemetrie | Game telemetry
scope.group.Diagnostics | Diagnose | Diagnostics
scope.sig.GasRaw | Gas Rohwert | Throttle raw
scope.sig.BrakeRaw | Bremse Rohwert | Brake raw
scope.sig.ClutchRaw | Kupplung Rohwert | Clutch raw
scope.sig.BrakeKg | Bremskraft | Brake force
scope.sig.GasCalibrated | Gas kalibriert | Throttle calibrated
scope.sig.BrakeCalibrated | Bremse kalibriert | Brake calibrated
scope.sig.ClutchCalibrated | Kupplung kalibriert | Clutch calibrated
scope.sig.GasOutput | Gas Ausgang | Throttle output
scope.sig.BrakeOutput | Bremse Ausgang | Brake output
scope.sig.ClutchOutput | Kupplung Ausgang | Clutch output
scope.sig.MotorBrake | Motor Bremse | Brake motor
scope.sig.MotorGas | Motor Gas | Throttle motor
scope.sig.MotorClutch | Motor Kupplung | Clutch motor
scope.sig.GameGas | Spiel: Gas | Game: throttle
scope.sig.GameBrake | Spiel: Bremse | Game: brake
scope.sig.GameClutch | Spiel: Kupplung | Game: clutch
scope.sig.GameAbs | Spiel: ABS | Game: ABS
scope.sig.GameTc | Spiel: TC | Game: TC
scope.sig.GameSpeed | Spiel: Geschwindigkeit | Game: speed
scope.sig.GameGear | Spiel: Gang (Rohwert) | Game: gear (raw)
scope.sig.GameWheelSlip | Spiel: Radschlupf | Game: wheel slip
scope.sig.DataAge | Datenalter | Data age
scope.sig.PacketInterval | Paketabstand | Packet interval
scope.sig.DataRate | Datenrate | Data rate
scope.sig.LinesPerRead | Zeilen je Lesevorgang | Lines per read
scope.sig.DeviceInterval | Paketabstand am ESP32 | Packet interval on ESP32
scope.sig.LostPackets | Verlorene Pakete | Lost packets
scope.event.ConnectionLost | Verbindung verloren | Connection lost
scope.event.ConnectionRestored | Verbindung wieder da | Connection restored
scope.event.DataGap | Datenluecke | Data gap
scope.event.Hx711NotReady | HX711 nicht bereit | HX711 not ready
scope.event.Spike | Signalspitze | Signal spike
scope.event.TelemetryLost | Spieltelemetrie weg | Game telemetry lost
scope.event.Marker | Markierung | Marker
nav.statistics | Statistik | Statistics
stat.since | Gezaehlt seit {0} | Counted since {0}
stat.note | Gezaehlt wird, solange SimPedals laeuft (auch im Systemtray). | Counting runs while SimPedals is running (also in the system tray).
stat.session | Diese Sitzung | This session
stat.today | Heute | Today
stat.total | Gesamt | Total
stat.operating | Betriebsstunden | Operating hours
stat.active | Aktiv gefahren | Active use
stat.game | Mit Spieltelemetrie | With game telemetry
stat.app | Programmlaufzeit | App runtime
stat.pedals | Pedale | Pedals
stat.gas | Gas | Throttle
stat.brake | Bremse | Brake
stat.clutch | Kupplung | Clutch
stat.presses | Betaetigungen | Presses
stat.perHour | Betaetigungen je aktive Stunde | Presses per active hour
stat.fullPresses | Vollausschlaege (ab 95 %) | Full presses (95 % and up)
stat.pressedTime | Zeit getreten | Time pressed
stat.fullTime | Zeit auf Vollanschlag | Time at full travel
stat.travel | Pedalweg (Vollhuebe) | Travel (full strokes)
stat.avgPeak | Mittlerer Spitzenwert | Average peak
stat.maxForce | Hoechste Bremskraft | Highest brake force
stat.peaks | Verteilung der Spitzenwerte | Distribution of peak values
stat.peaksHint | Wie weit wurde das Pedal je Betaetigung getreten? | How far was the pedal pressed on each press?
stat.motors | Vibrationsmotoren | Vibration motors
stat.motorBrake | Bremse / ABS | Brake / ABS
stat.motorGas | Gas / TC | Throttle / TC
stat.motorClutch | Kupplung | Clutch
stat.runTime | Laufzeit | Run time
stat.fullLoad | Laufzeit umgerechnet auf Volllast | Full-load equivalent
stat.avgLevel | Mittlere Staerke | Average level
stat.maxLevel | Hoechste Staerke | Highest level
stat.effects | Ausgeloeste Effekte | Triggered effects
stat.longest | Laengster Effekt | Longest effect
stat.resetMotor | Zaehler zuruecksetzen (Motortausch) | Reset counter (motor replaced)
stat.resetMotorConfirm | Alle Zaehler fuer den Motor "{0}" loeschen? | Delete all counters for the motor "{0}"?
stat.events | Fahrt und Verbindung | Driving and connection
stat.abs | ABS-Eingriffe | ABS interventions
stat.tc | TC-Eingriffe | TC interventions
stat.shifts | Gangwechsel | Gear shifts
stat.connections | Verbindungen zum ESP32 | Connections to the ESP32
stat.losses | Verbindungsabbrueche | Connection losses
stat.days | Letzte 14 Tage | Last 14 days
stat.daysHint | Balken = Betriebsstunden je Tag | Bars = operating hours per day
stat.dayDetail | {0} Bremsungen | {0} brake presses
stat.export | Tageswerte als CSV speichern | Save daily values as CSV
stat.exported | CSV gespeichert | CSV saved
stat.reset | Gesamte Statistik loeschen | Delete all statistics
stat.resetConfirm | Wirklich alle Betriebsstunden und Statistiken loeschen? | Really delete all operating hours and statistics?
""";
}
