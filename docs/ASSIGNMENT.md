# Pedale in ACC und Assetto Corsa zuweisen

Vorher: vJoy läuft, die Pedale sind kalibriert, auf der Controller-Seite bewegen sich im Bereich „Das sieht Windows“ die Achsen X, Y, Z.
Wichtig: **Die App muss laufen, solange du fährst.** Sie schreibt die Achsen in vJoy.

Zuordnung der App: Gas → **X**, Bremse → **Y**, Kupplung → **Z**.

Die genauen Menünamen können je nach Spielversion abweichen; die Schritte beschreiben den üblichen Ablauf.

## Assetto Corsa Competizione

1. Spiel starten, *Einstellungen → Steuerung*.
2. Als Controller das Gerät **vJoy** wählen (neben Lenkrad ggf. ein zweites Gerät hinzufügen).
3. Bei der Belegung *Gas*, *Bremse* und *Kupplung* jeweils auswählen und das Pedal drücken. ACC erkennt die bewegte Achse.
4. Prüfen, dass die Achse nicht invertiert ist (Pedal los = 0 %, voll = 100 %). Falls doch: in der App *Achse invertieren* verwenden statt im Spiel doppelt zu korrigieren.
5. Kupplung nur zuweisen, wenn sie angeschlossen ist.
6. Telemetrie benötigt in ACC kein extra Einschalten; die App liest das Shared Memory.

## Assetto Corsa

1. *Optionen → Steuerung*, Controller **vJoy** wählen bzw. hinzufügen.
2. Bei den Achsen *Gas*, *Bremse*, *Kupplung* die Zuweisung starten und das Pedal drücken.
3. Im Dialog die Anzeige prüfen; bei Bedarf Gamma/Kennlinie im Spiel auf linear lassen und Kennlinien nur in der App einstellen.
4. Für ABS/TC-Vibration mit UDP-Telemetrie muss das Spiel lokal laufen; die App verbindet sich selbst auf Port 9996.

## Wenn eine Achse nicht erkannt wird

- Controller-Seite: *Achsentest* einschalten und im Spiel zuweisen. Beim Test bewegen sich die Achsen automatisch.
- Achsen X/Y/Z müssen in `vJoyConf` aktiv sein.
- Das Spiel erst **nach** dem Start der App öffnen.
- Mehrere vJoy-Geräte: in der App die richtige Gerätenummer wählen.
