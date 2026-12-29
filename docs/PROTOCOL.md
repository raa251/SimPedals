# ESP32-Protokoll

USB-Serial, 115200 Baud, 8N1. Pro Zeile ein JSON-Objekt (UTF-8, Abschluss `\n`). Zeilen über der Maximallänge werden verworfen.
DTR ist an, RTS aus (wichtig bei ESP32-C3, sonst kann ein Reset ausgelöst werden).

## ESP32 → PC

Telemetrie, 50 Hz:

```json
{"type":"telemetry","gasRaw":2100,"gasAxis":500,"clutchRaw":1800,"clutchPresent":true,"clutchAxis":700,
 "brakeRaw":50000,"brakeKg":12.5,"brakeAxis":650,"hx711Ready":true,"hx711Rate":80,"seq":1234,"ms":56789}
```

`hx711Ready` ist `true`, solange in den letzten 500 ms ein neuer Wert kam. `hx711Rate` (optional) ist die gemessene Abtastrate in Hz; unter 40 Hz zeigt die App einen Hinweis, keinen Fehler.

`seq` (Paketzähler) und `ms` (`millis()` beim Senden) sind optional und dienen der Diagnose von Datenlücken im Scope.

Konfiguration als Antwort auf `getConfig` (Felder wie im `config`-Befehl; Pflichtfelder: `gasMin`, `gasMax`, `brakeMin`, `brakeMax`).
Eine Nachricht mit `fw`, `firmware` oder `version` wird als Firmware-Version angezeigt.

Die App verwendet für den Controller die **Rohwerte** und rechnet selbst (Kalibrierung, Deadzones, Kennlinie). Die `*Axis`-Felder der Firmware werden nicht für den Controller genutzt.

## PC → ESP32

| Befehl | Zweck |
|---|---|
| `{"cmd":"ping"}` | Erkennung / Lebenszeichen |
| `{"cmd":"getConfig"}` | Konfiguration anfordern |
| `{"cmd":"tare"}` | HX711-Tara |
| `{"cmd":"stop"}` | Motoren sofort aus |
| `{"cmd":"motors","brake":0..255,"gas":0..255,"clutch":0..255}` | Motorwerte, alle ca. 100 ms |
| `{"cmd":"config", ...}` | Konfiguration schreiben |

```json
{"cmd":"config","gasMin":300,"gasMax":3800,"gasDeadzone":0.02,"gasInvert":false,
 "clutchMin":300,"clutchMax":3800,"clutchDeadzone":0.02,"clutchInvert":false,
 "brakeMin":0,"brakeMax":100000,"brakeDeadzone":0.01,"brakeInvert":false,"loadcellCountsPerKg":1000}
```

## Erwartetes Firmware-Verhalten

- Ohne `motors`-Befehl innerhalb des Firmware-Timeouts: Motoren aus.
- `stop`: Motoren sofort aus.
- Ist die Kupplung nicht erkannt: `clutchPresent:false`.
