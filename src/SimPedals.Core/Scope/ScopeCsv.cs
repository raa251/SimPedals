using System.Globalization;
using System.Text;

namespace SimPedals.Core.Scope;

/// <summary>
/// CSV mit ';' als Trennzeichen (oeffnet in deutschem Excel direkt). Zahlen mit dem angegebenen Dezimaltrennzeichen;
/// beim Laden werden Komma und Punkt akzeptiert. Spalten: Zeit, alle Signale, Ereignis.
/// </summary>
public static class ScopeCsv
{
    public static void Write(TextWriter writer, ScopeData data, double from, double to, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        writer.Write("time_s");
        foreach (var info in ScopeSignals.All) writer.Write(";" + info.Signal);
        writer.WriteLine(";Event");

        var events = data.Events.Where(e => e.Time >= from && e.Time <= to).OrderBy(e => e.Time).ToList();
        var next = 0;
        var line = new StringBuilder();
        for (var i = data.LowerBound(from); i < data.Count && data.TimeAt(i) <= to; i++)
        {
            var t = data.TimeAt(i);
            line.Clear().Append(t.ToString("0.0000", culture));
            foreach (var info in ScopeSignals.All)
            {
                var v = data.ValueAt(info.Signal, i);
                line.Append(';');
                if (!float.IsNaN(v)) line.Append(v.ToString("0.###", culture));
            }

            line.Append(';');
            var first = true;
            while (next < events.Count && events[next].Time <= t)
            {
                var e = events[next++];
                if (!first) line.Append(',');
                line.Append(e.Kind);
                if (e.Signal is { } s) line.Append(':').Append(s);
                first = false;
            }
            writer.WriteLine(line.ToString());
        }
    }

    /// <summary>Laedt eine exportierte Aufzeichnung. Fehlerhafte Zeilen werden uebersprungen, unbekannte Spalten ignoriert.</summary>
    public static ScopeData Read(TextReader reader, DateTime? startUtc = null)
    {
        var header = reader.ReadLine()?.Split(';');
        if (header == null || header.Length < 2 || header[0] != "time_s")
            throw new FormatException("Keine SimPedals-Aufzeichnung (Kopfzeile fehlt).");

        var columns = header.Select(h => Enum.TryParse<ScopeSignal>(h, out var s) && Enum.IsDefined(s) ? (int)s : -1).ToArray();
        var recorder = new ScopeRecorderBuilder();
        var values = new float[ScopeSignals.Count];
        var last = double.NegativeInfinity;

        while (reader.ReadLine() is { } line)
        {
            var parts = line.Split(';');
            if (parts.Length != header.Length || !TryNumber(parts[0], out var time) || time <= last) continue;
            last = time;

            Array.Fill(values, float.NaN);
            for (var c = 1; c < parts.Length; c++)
                if (columns[c] >= 0 && TryNumber(parts[c], out var v)) values[columns[c]] = (float)v;
            recorder.Add(time, values);

            var eventColumn = Array.IndexOf(header, "Event");
            if (eventColumn < 0 || parts[eventColumn].Length == 0) continue;
            foreach (var item in parts[eventColumn].Split(','))
            {
                var p = item.Split(':');
                if (!Enum.TryParse<ScopeEventKind>(p[0], out var kind)) continue;
                ScopeSignal? signal = p.Length > 1 && Enum.TryParse<ScopeSignal>(p[1], out var s) ? s : null;
                recorder.Events.Add(new ScopeEvent(time, kind, signal));
            }
        }
        return recorder.Build(startUtc ?? DateTime.UnixEpoch);
    }

    private static bool TryNumber(string s, out double value) =>
        double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);
}

/// <summary>Baut eine <see cref="ScopeData"/> aus geladenen Werten (ohne Ratenbegrenzung und Ereigniserkennung).</summary>
internal sealed class ScopeRecorderBuilder
{
    private readonly List<ScopeChunk> _chunks = new();
    private int _count;

    public List<ScopeEvent> Events { get; } = new();

    public void Add(double time, float[] values)
    {
        var i = _count % ScopeChunk.Size;
        if (i == 0) _chunks.Add(new ScopeChunk());
        var chunk = _chunks[^1];
        chunk.Time[i] = time;
        for (var s = 0; s < values.Length; s++) chunk.Values[s][i] = values[s];
        _count++;
    }

    public ScopeData Build(DateTime startUtc) => new(_chunks.ToArray(), _count, Events, startUtc);
}
