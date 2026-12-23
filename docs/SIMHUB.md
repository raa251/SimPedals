# SimHub-Integration (Plan, nicht umgesetzt)

SimHub ist optional. Eine Anbindung ist **nur geplant**; nichts davon ist implementiert oder geprüft.

Mögliche Wege, vor der Umsetzung gegen die SimHub-Dokumentation zu prüfen:

1. SimHub-eigene Ausgaben (z. B. UDP/Custom-Serial-Ausgabe) auf einen neuen `ITelemetryAdapter` abbilden.
2. SimHub liest weiterhin die Spiele; die App erhält nur ABS/TC-Signale über einen dokumentierten Weg.

Voraussetzung: Die Adapter-Schnittstelle (`ITelemetryAdapter`, `TelemetryData`) bleibt unverändert; ein Adapter liefert nur Felder, die SimHub tatsächlich bereitstellt (alles andere `null`).
