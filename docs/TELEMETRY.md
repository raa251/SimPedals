# Spiel-Telemetrie

Zustände: *Kein Spiel*, *Spiel erkannt*, *Telemetrie wird empfangen*, *Telemetrie veraltet*, *Telemetriefehler*.
Werte werden **nur im Zustand „empfangen“** ausgewertet. Jedes Feld ist nullable; `null` heißt „nicht geliefert“ und löst keinen Effekt aus.

## ACC und Assetto Corsa – Shared Memory

Genutzt wird das dokumentierte Shared Memory `Local\acpmf_physics` und `Local\acpmf_graphics` (gleiche Mapping-Namen für AC und ACC).
Prozesse: ACC `AC2-Win64-Shipping`, AC `acs` / `acs_x86`.

Offsets in `acpmf_physics` (4-Byte-Packing, Feldreihenfolge der SPageFilePhysics-Struktur, aus Community-Wrappern abgeleitet):

| Feld | Offset |
|---|---|
| packetId | 0 |
| gas | 4 |
| brake | 8 |
| gear | 16 |
| speedKmh | 28 |
| wheelSlip (4 × float) | 56 |
| tc | 204 |
| abs | 252 |
| clutch | 364 |
| tcInAction | 672 |
| absInAction | 676 |
| brakePressure (4 × float) | 716 |

`acpmf_graphics`: `status` bei Offset 4 (2 = live).

**Nicht verifiziert:** Die Offsets wurden nicht gegen ein laufendes Spiel geprüft. Ob `abs`/`tc` als Stärke oder als Einstellung zu lesen sind, ist ungeklärt; deshalb entscheiden die „in action“-Flags, ob ein Eingriff stattfindet. Die Stärke wird nur genutzt, wenn sie plausibel ist. Die offizielle ACC-Dokumentation war in der Entwicklungsumgebung nicht abrufbar.
Der Radschlupf-Wert ist ungeprüft und wird nur für das optionale Wheelspin-Feedback verwendet (standardmäßig aus).

## Assetto Corsa – UDP

Port 9996. Ablauf: Handshake (`identifier, version, operationId = 0`), Antwort abwarten, dann Subscribe (`operationId = 1`, Update), am Ende Dismiss (`3`).
RTCarInfo (328 Bytes): `size` bei 4, `speedKmh` bei 8, Flags ab 20 (`absInAction` 21, `tcInAction` 22), `gas` 56, `brake` 60, `clutch` 64, `gear` 76. Eine gepackte Variante wird über das `size`-Feld erkannt.
Auch hier gilt: nicht gegen das Spiel geprüft.

## Gangwechsel / Impuls

Ein Impuls der Kupplung entsteht nur bei einer Änderung des Gang-Rohwerts im Zustand „empfangen“.

## So prüfst du es

1. Spiel starten, Fahrzeug fahren (nicht im Menü).
2. Telemetrie-Seite: Status „Telemetrie wird empfangen“, Werte bewegen sich.
3. Bei falschen Werten: Offsets in `AccPhysicsParser` bzw. `AcRtCarInfoParser` anpassen und die Tests erweitern.
