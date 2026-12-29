using System.Globalization;
using System.Text;
using System.Text.Json;
using SimPedals.Core.Models;

namespace SimPedals.Core.SerialCommunication;

public abstract record DeviceMessage;

public sealed record TelemetryMessage(DeviceTelemetry Telemetry) : DeviceMessage;

public sealed record ConfigMessage(DeviceConfig Config) : DeviceMessage;

/// <summary>Alle anderen gueltigen Nachrichten (pong, ack, error, hello, ...).</summary>
public sealed record GenericMessage(string Type, string? FirmwareVersion, string? Text) : DeviceMessage;

/// <summary>
/// Robuster Parser fuer eine JSON-Zeile des ESP32. Wirft nie: fehlerhafte, unvollstaendige oder
/// ueberlange Zeilen liefern false + Fehlertext.
/// </summary>
public static class JsonLineParser
{
    public const int MaxLineLength = 8192;

    public static bool TryParse(string? line, DateTime nowUtc, out DeviceMessage? message, out string? error)
    {
        message = null;
        error = null;

        try
        {
            if (string.IsNullOrWhiteSpace(line)) { error = "leere Zeile"; return false; }
            var text = line.Trim();
            if (text.Length > MaxLineLength) { error = "Zeile zu lang"; return false; }
            if (text[0] != '{' || text[^1] != '}') { error = "kein JSON-Objekt (unvollstaendig?)"; return false; }

            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "kein JSON-Objekt"; return false; }

            var type = GetString(root, "type");
            if (string.IsNullOrEmpty(type)) { error = "Feld 'type' fehlt"; return false; }

            switch (type.ToLowerInvariant())
            {
                case "telemetry":
                    return ParseTelemetry(root, nowUtc, out message, out error);
                case "config":
                    return ParseConfig(root, out message, out error);
                default:
                    var fw = GetString(root, "fw") ?? GetString(root, "firmware") ?? GetString(root, "version");
                    message = new GenericMessage(type, fw, GetString(root, "message") ?? GetString(root, "text"));
                    return true;
            }
        }
        catch (JsonException ex)
        {
            error = "JSON-Fehler: " + ex.Message;
            return false;
        }
        catch (Exception ex)
        {
            error = "Unerwarteter Parserfehler: " + ex.Message;
            return false;
        }
    }

    private static bool ParseTelemetry(JsonElement root, DateTime nowUtc, out DeviceMessage? message, out string? error)
    {
        message = null;
        error = null;

        // Gas und Bremse sind Pflicht; alles andere wird tolerant mit sicheren Standardwerten gelesen.
        if (!TryInt(root, "gasRaw", out var gasRaw) || !TryInt(root, "brakeRaw", out var brakeRaw))
        {
            error = "Telemetrie unvollstaendig (gasRaw/brakeRaw fehlen)";
            return false;
        }

        TryInt(root, "gasAxis", out var gasAxis);
        TryInt(root, "clutchRaw", out var clutchRaw);
        TryInt(root, "clutchAxis", out var clutchAxis);
        TryInt(root, "brakeAxis", out var brakeAxis);
        var brakeKg = TryDouble(root, "brakeKg", out var kg) && double.IsFinite(kg) ? kg : 0;
        var clutchPresent = GetBool(root, "clutchPresent") ?? false;
        var hx711Ready = GetBool(root, "hx711Ready") ?? false;

        var hx711Rate = TryDouble(root, "hx711Rate", out var rate) && rate > 0 ? rate : 0;

        message = new TelemetryMessage(new DeviceTelemetry(gasRaw, gasAxis, clutchRaw, clutchPresent, clutchAxis, brakeRaw, brakeKg, brakeAxis, hx711Ready, nowUtc, hx711Rate,
            TryCounter(root, "seq"), TryCounter(root, "ms")));
        return true;
    }

    private static bool ParseConfig(JsonElement root, out DeviceMessage? message, out string? error)
    {
        message = null;
        error = null;
        if (!TryInt(root, "gasMin", out var gasMin) || !TryInt(root, "gasMax", out var gasMax) ||
            !TryInt(root, "brakeMin", out var brakeMin) || !TryInt(root, "brakeMax", out var brakeMax))
        {
            error = "Konfiguration unvollstaendig (gasMin/gasMax/brakeMin/brakeMax fehlen)";
            return false;
        }

        var cfg = new DeviceConfig { GasMin = gasMin, GasMax = gasMax, BrakeMin = brakeMin, BrakeMax = brakeMax };
        if (TryInt(root, "clutchMin", out var cMin)) cfg.ClutchMin = cMin;
        if (TryInt(root, "clutchMax", out var cMax)) cfg.ClutchMax = cMax;
        if (TryDouble(root, "gasDeadzone", out var gd)) cfg.GasDeadzone = gd;
        if (TryDouble(root, "clutchDeadzone", out var cd)) cfg.ClutchDeadzone = cd;
        if (TryDouble(root, "brakeDeadzone", out var bd)) cfg.BrakeDeadzone = bd;
        if (TryDouble(root, "loadcellCountsPerKg", out var cpk)) cfg.LoadcellCountsPerKg = cpk;
        cfg.GasInvert = GetBool(root, "gasInvert") ?? false;
        cfg.ClutchInvert = GetBool(root, "clutchInvert") ?? false;
        cfg.BrakeInvert = GetBool(root, "brakeInvert") ?? false;

        message = new ConfigMessage(cfg);
        return true;
    }

    private static string? GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool? GetBool(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => v.TryGetDouble(out var d) ? d != 0 : null,
            _ => null,
        };
    }

    private static bool TryDouble(JsonElement root, string name, out double value)
    {
        value = 0;
        if (!root.TryGetProperty(name, out var v)) return false;
        if (v.ValueKind == JsonValueKind.Number) return v.TryGetDouble(out value) && double.IsFinite(value);
        if (v.ValueKind == JsonValueKind.String)
            return double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
        return false;
    }

    private static long TryCounter(JsonElement root, string name) =>
        TryDouble(root, name, out var d) && d >= 0 && d <= uint.MaxValue ? (long)d : -1;

    private static bool TryInt(JsonElement root, string name, out int value)
    {
        value = 0;
        if (!TryDouble(root, name, out var d)) return false;
        if (Math.Abs(d) > 2_000_000_000d) return false;
        value = (int)Math.Round(d);
        return true;
    }
}

/// <summary>Erzeugt die JSON-Befehle fuer den ESP32 (eine Zeile, ohne Zeilenumbruch).</summary>
public static class Commands
{
    public const string Ping = "{\"cmd\":\"ping\"}";
    public const string GetConfig = "{\"cmd\":\"getConfig\"}";
    public const string Tare = "{\"cmd\":\"tare\"}";
    public const string Stop = "{\"cmd\":\"stop\"}";

    public static string Motors(byte brake, byte gas, byte clutch) =>
        string.Create(CultureInfo.InvariantCulture, $"{{\"cmd\":\"motors\",\"brake\":{brake},\"gas\":{gas},\"clutch\":{clutch}}}");

    public static string Config(DeviceConfig c)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteString("cmd", "config");
            w.WriteNumber("gasMin", c.GasMin);
            w.WriteNumber("gasMax", c.GasMax);
            w.WriteNumber("gasDeadzone", c.GasDeadzone);
            w.WriteBoolean("gasInvert", c.GasInvert);
            w.WriteNumber("clutchMin", c.ClutchMin);
            w.WriteNumber("clutchMax", c.ClutchMax);
            w.WriteNumber("clutchDeadzone", c.ClutchDeadzone);
            w.WriteBoolean("clutchInvert", c.ClutchInvert);
            w.WriteNumber("brakeMin", c.BrakeMin);
            w.WriteNumber("brakeMax", c.BrakeMax);
            w.WriteNumber("brakeDeadzone", c.BrakeDeadzone);
            w.WriteBoolean("brakeInvert", c.BrakeInvert);
            w.WriteNumber("loadcellCountsPerKg", c.LoadcellCountsPerKg);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}

/// <summary>Setzt eingehende Textbloecke zu vollstaendigen Zeilen zusammen. Ueberlange Zeilen werden verworfen.</summary>
public sealed class LineAssembler
{
    private readonly StringBuilder _sb = new();
    private readonly int _max;
    private bool _discarding;

    public LineAssembler(int maxLength = JsonLineParser.MaxLineLength) => _max = maxLength;

    public int OverflowCount { get; private set; }

    public void Append(ReadOnlySpan<char> chunk, List<string> lines)
    {
        foreach (var c in chunk)
        {
            if (c == '\n')
            {
                if (!_discarding && _sb.Length > 0) lines.Add(_sb.ToString());
                _sb.Clear();
                _discarding = false;
            }
            else if (c == '\r' || _discarding)
            {
                continue;
            }
            else if (_sb.Length >= _max)
            {
                _discarding = true;
                _sb.Clear();
                OverflowCount++;
            }
            else
            {
                _sb.Append(c);
            }
        }
    }
}
