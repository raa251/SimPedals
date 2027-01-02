namespace SimPedals.Core.Statistics;

/// <summary>Zaehler eines Pedals.</summary>
public sealed class PedalStats
{
    public const int PeakBins = 10;

    /// <summary>Anzahl Betaetigungen (ueber 10 %, danach wieder unter 5 %).</summary>
    public long Actuations { get; set; }

    /// <summary>Anzahl Vollausschlaege (ab 95 %).</summary>
    public long FullPresses { get; set; }

    /// <summary>Zeit mit mehr als 5 % Pedalweg (s).</summary>
    public double PressedSeconds { get; set; }

    /// <summary>Zeit ab 95 % (s).</summary>
    public double FullSeconds { get; set; }

    /// <summary>Zurueckgelegter Weg in Vollhueben (0..100 % = 1, hin und zurueck = 2).</summary>
    public double Travel { get; set; }

    /// <summary>Summe der Spitzenwerte aller abgeschlossenen Betaetigungen (0..1 je Betaetigung).</summary>
    public double PeakSum { get; set; }

    /// <summary>Abgeschlossene Betaetigungen (Grundlage fuer Mittelwert und Verteilung).</summary>
    public long PeakCount { get; set; }

    /// <summary>Verteilung der Spitzenwerte in 10-%-Schritten.</summary>
    public long[] PeakHistogram { get; set; } = new long[PeakBins];

    /// <summary>Hoechste gemessene Bremskraft (kg); nur Bremse mit kalibrierter Loadcell.</summary>
    public double MaxKg { get; set; }

    public double AveragePeak => PeakCount > 0 ? PeakSum / PeakCount : 0;
}

/// <summary>Zaehler eines Vibrationsmotors.</summary>
public sealed class MotorStats
{
    /// <summary>Zeit, in der der Motor bestromt war (s); Pausen beim Pulsieren zaehlen nicht.</summary>
    public double RunSeconds { get; set; }

    /// <summary>Laufzeit umgerechnet auf Vollgas (Sekunden x PWM/255).</summary>
    public double FullLoadSeconds { get; set; }

    /// <summary>Ausgeloeste Effekte (Pulse mit weniger als 0,6 s Pause gehoeren zum selben Effekt).</summary>
    public long Effects { get; set; }

    public double LongestEffectSeconds { get; set; }
    public double MaxPercent { get; set; }

    public double AveragePercent => RunSeconds > 0 ? FullLoadSeconds / RunSeconds * 100 : 0;
}

/// <summary>Alle Zaehler eines Zeitraums (Gesamt, Sitzung oder ein Tag).</summary>
public sealed class StatCounters
{
    /// <summary>Programm lief (s).</summary>
    public double AppSeconds { get; set; }

    /// <summary>Betriebsstunden: ESP32 verbunden und Pedaldaten aktuell (s).</summary>
    public double OperatingSeconds { get; set; }

    /// <summary>Zeit, in der mindestens ein Pedal betaetigt war, plus 5 s Nachlauf (s).</summary>
    public double ActiveSeconds { get; set; }

    /// <summary>Zeit mit empfangener Spieltelemetrie (s).</summary>
    public double GameSeconds { get; set; }

    public long Connections { get; set; }
    public long ConnectionLosses { get; set; }
    public long AbsEvents { get; set; }
    public long TcEvents { get; set; }
    public long GearShifts { get; set; }

    public PedalStats Gas { get; set; } = new();
    public PedalStats Brake { get; set; } = new();
    public PedalStats Clutch { get; set; } = new();

    public MotorStats MotorBrake { get; set; } = new();
    public MotorStats MotorGas { get; set; } = new();
    public MotorStats MotorClutch { get; set; } = new();

    /// <summary>Ersetzt nach dem Laden fehlende Objekte (von Hand geaenderte oder alte Datei).</summary>
    public void Normalize()
    {
        Gas = Fix(Gas);
        Brake = Fix(Brake);
        Clutch = Fix(Clutch);
        MotorBrake ??= new();
        MotorGas ??= new();
        MotorClutch ??= new();

        static PedalStats Fix(PedalStats? p)
        {
            p ??= new();
            if (p.PeakHistogram is not { Length: PedalStats.PeakBins })
            {
                var bins = new long[PedalStats.PeakBins];
                if (p.PeakHistogram != null)
                    Array.Copy(p.PeakHistogram, bins, Math.Min(bins.Length, p.PeakHistogram.Length));
                p.PeakHistogram = bins;
            }
            return p;
        }
    }
}

public sealed class DayStats
{
    /// <summary>Lokales Datum "yyyy-MM-dd".</summary>
    public string Date { get; set; } = "";
    public StatCounters Counters { get; set; } = new();
}

/// <summary>Inhalt der Datei statistics.json.</summary>
public sealed class UsageData
{
    /// <summary>Beginn der Gesamtzaehlung (lokales Datum "yyyy-MM-dd").</summary>
    public string Since { get; set; } = "";
    public StatCounters Total { get; set; } = new();
    public List<DayStats> Days { get; set; } = new();
}
