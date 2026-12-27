namespace SimPedals.Core.Scope;

/// <summary>Speicherblock. Wird nur angehaengt; bereits geschriebene Werte aendern sich nie.</summary>
internal sealed class ScopeChunk
{
    public const int Size = 2048;
    public readonly double[] Time = new double[Size];
    public readonly float[][] Values;

    public ScopeChunk()
    {
        Values = new float[ScopeSignals.Count][];
        for (var i = 0; i < Values.Length; i++) Values[i] = new float[Size];
    }
}

/// <summary>Min/Max eines Signals innerhalb einer Bildspalte. NaN = keine Daten.</summary>
public readonly record struct ScopeColumn(float Min, float Max, float First, float Last)
{
    public static readonly ScopeColumn Empty = new(float.NaN, float.NaN, float.NaN, float.NaN);
    public bool HasData => !float.IsNaN(Min);
}

public readonly record struct ScopeStats(int Count, double Min, double Max, double Average, double StdDev)
{
    public double PeakToPeak => Max - Min;
}

/// <summary>
/// Unveraenderliche Sicht auf die Aufzeichnung. Kostet fast nichts (nur Verweise auf die Speicherbloecke) und bleibt
/// gueltig, auch wenn im Hintergrund weiter aufgezeichnet wird und alte Daten aus dem Puffer fallen.
/// </summary>
public sealed class ScopeData
{
    private readonly ScopeChunk[] _chunks;

    internal ScopeData(ScopeChunk[] chunks, int count, IReadOnlyList<ScopeEvent> events, DateTime startUtc)
    {
        _chunks = chunks;
        Count = count;
        Events = events;
        StartUtc = startUtc;
    }

    public static ScopeData Empty { get; } = new(Array.Empty<ScopeChunk>(), 0, Array.Empty<ScopeEvent>(), DateTime.UnixEpoch);

    public int Count { get; }
    public IReadOnlyList<ScopeEvent> Events { get; }

    /// <summary>Uhrzeit zum Zeitpunkt 0.</summary>
    public DateTime StartUtc { get; }

    public double FirstTime => Count > 0 ? TimeAt(0) : 0;
    public double LastTime => Count > 0 ? TimeAt(Count - 1) : 0;

    public double TimeAt(int index) => _chunks[index / ScopeChunk.Size].Time[index % ScopeChunk.Size];

    public float ValueAt(ScopeSignal signal, int index) =>
        _chunks[index / ScopeChunk.Size].Values[(int)signal][index % ScopeChunk.Size];

    /// <summary>Index des ersten Messpunkts mit Zeit &gt;= time (Count, wenn keiner).</summary>
    public int LowerBound(double time)
    {
        int lo = 0, hi = Count;
        while (lo < hi)
        {
            var mid = (lo + hi) >> 1;
            if (TimeAt(mid) < time) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    /// <summary>Letzter Messpunkt bis zum Zeitpunkt (Cursorablesung). -1, wenn davor nichts aufgezeichnet ist.</summary>
    public int IndexAt(double time)
    {
        var i = LowerBound(time);
        if (i < Count && TimeAt(i) <= time) return i;
        return i - 1;
    }

    /// <summary>
    /// Verdichtet den Zeitbereich auf eine Spalte je Bildpunkt. Min/Max bleiben erhalten, damit auch kurze Spitzen
    /// bei weit herausgezoomter Ansicht sichtbar sind.
    /// </summary>
    public void Decimate(ScopeSignal signal, double from, double to, Span<ScopeColumn> columns)
    {
        columns.Fill(ScopeColumn.Empty);
        if (Count == 0 || columns.Length == 0 || !(to > from)) return;

        var scale = columns.Length / (to - from);
        for (var i = LowerBound(from); i < Count; i++)
        {
            var t = TimeAt(i);
            if (t > to) break;
            var v = ValueAt(signal, i);
            if (float.IsNaN(v)) continue;

            var x = Math.Min(columns.Length - 1, (int)((t - from) * scale));
            var c = columns[x];
            columns[x] = c.HasData
                ? new ScopeColumn(Math.Min(c.Min, v), Math.Max(c.Max, v), c.First, v)
                : new ScopeColumn(v, v, v, v);
        }
    }

    public ScopeStats Statistics(ScopeSignal signal, double from, double to)
    {
        var n = 0;
        double min = double.MaxValue, max = double.MinValue, mean = 0, m2 = 0;
        for (var i = LowerBound(from); i < Count && TimeAt(i) <= to; i++)
        {
            double v = ValueAt(signal, i);
            if (double.IsNaN(v)) continue;
            n++;
            min = Math.Min(min, v);
            max = Math.Max(max, v);
            var d = v - mean; // Welford: numerisch stabil auch bei grossen Loadcell-Werten
            mean += d / n;
            m2 += d * (v - mean);
        }
        return n == 0
            ? new ScopeStats(0, double.NaN, double.NaN, double.NaN, double.NaN)
            : new ScopeStats(n, min, max, mean, Math.Sqrt(m2 / n));
    }
}
