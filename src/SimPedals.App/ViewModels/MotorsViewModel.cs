using System.Windows.Input;
using SimPedals.Core.Haptics;
using SimPedals.Core.Localization;
using SimPedals.Core.Services;
using SimPedals.Core.SerialCommunication;

namespace SimPedals.App.ViewModels;

/// <summary>Gemeinsame Bedienung eines Vibrationsmotors. Aenderungen gehen direkt ins aktive Profil.</summary>
public abstract class MotorViewModelBase : ObservableObject
{
    protected readonly AppCore Core;
    private readonly Func<MotorSettingsBase> _get;
    private double _levelPercent;
    private string _status = "";
    private bool _active;

    protected MotorViewModelBase(AppCore core, MotorId motor, string titleKey, Func<MotorSettingsBase> get)
    {
        Core = core;
        Motor = motor;
        TitleKey = titleKey;
        _get = get;
        TestCommand = new RelayCommand(() => Core.TestMotor(Motor));
    }

    public MotorId Motor { get; }
    public string TitleKey { get; }
    public string Title => Loc.Instance.T(TitleKey);
    public ICommand TestCommand { get; }

    protected MotorSettingsBase Base => _get();

    public bool Enabled { get => Base.Enabled; set => Mod(() => Base.Enabled = value); }
    public double Intensity { get => Math.Round(Base.Intensity); set => Mod(() => Base.Intensity = Math.Clamp(value, 0, 100)); }

    public double MinIntensity
    {
        get => Math.Round(Base.MinIntensity);
        set => Mod(() =>
        {
            Base.MinIntensity = Math.Clamp(value, 0, 100);
            if (Base.MaxIntensity < Base.MinIntensity) Base.MaxIntensity = Base.MinIntensity;
        });
    }

    public double MaxIntensity
    {
        get => Math.Round(Base.MaxIntensity);
        set => Mod(() =>
        {
            Base.MaxIntensity = Math.Clamp(value, 0, 100);
            if (Base.MinIntensity > Base.MaxIntensity) Base.MinIntensity = Base.MaxIntensity;
        });
    }

    public double FrequencyHz { get => Math.Round(Base.FrequencyHz, 1); set => Mod(() => Base.FrequencyHz = Math.Clamp(value, 0, 60)); }
    public double Response { get => Math.Round(Base.Response, 2); set => Mod(() => Base.Response = Math.Clamp(value, 0.2, 5)); }

    /// <summary>Aktuell ausgegebene Staerke 0..100 (aus dem Echtzeit-Snapshot).</summary>
    public double LevelPercent { get => _levelPercent; private set => Set(ref _levelPercent, value); }
    public bool Active { get => _active; private set => Set(ref _active, value); }
    public string StatusText { get => _status; private set => Set(ref _status, value); }

    /// <summary>Fuehrt eine Aenderung aus, markiert das Profil als geaendert und aktualisiert alle Felder (gegenseitige Begrenzungen).</summary>
    protected void Mod(Action change)
    {
        change();
        Core.NotifyProfileEdited();
        Raise(string.Empty);
    }

    protected static double Pct(double fraction) => Math.Round(fraction * 100, 1);

    public void Reload() => Raise(string.Empty);

    public void LanguageChanged() => Raise(nameof(Title));

    public void Update(PedalSnapshot s, MotorOutput output, bool available)
    {
        var loc = Loc.Instance;
        LevelPercent = available ? output.Percent : 0;
        Active = available && output.Active;
        StatusText = !available ? loc.T("mot.status.noClutch")
            : s.Connection != ConnectionState.Connected ? loc.T("mot.status.noDevice")
            : Core.IsMotorTesting(Motor) ? loc.T("mot.status.test")
            : !Enabled ? loc.T("mot.status.off")
            : output.Active ? loc.T("mot.status.active")
            : loc.T("mot.status.idle");
    }
}

public sealed class BrakeMotorViewModel : MotorViewModelBase
{
    public BrakeMotorViewModel(AppCore core)
        : base(core, MotorId.Brake, "mot.brake", () => core.Profiles.Active.Haptics.Brake)
    {
    }

    private BrakeMotorSettings S => Core.Profiles.Active.Haptics.Brake;

    public double AbsThresholdPct { get => Pct(S.AbsThreshold); set => Mod(() => S.AbsThreshold = Math.Clamp(value / 100, 0, 1)); }
    public bool HardBrakingEnabled { get => S.HardBrakingEnabled; set => Mod(() => S.HardBrakingEnabled = value); }
    public double HardBrakingThresholdPct { get => Pct(S.HardBrakingThreshold); set => Mod(() => S.HardBrakingThreshold = Math.Clamp(value / 100, 0, 1)); }
    public double HardBrakingIntensity { get => Math.Round(S.HardBrakingIntensity); set => Mod(() => S.HardBrakingIntensity = Math.Clamp(value, 0, 100)); }
}

public sealed class GasMotorViewModel : MotorViewModelBase
{
    public GasMotorViewModel(AppCore core)
        : base(core, MotorId.Gas, "mot.gas", () => core.Profiles.Active.Haptics.Gas)
    {
    }

    private GasMotorSettings S => Core.Profiles.Active.Haptics.Gas;

    public double TcThresholdPct { get => Pct(S.TcThreshold); set => Mod(() => S.TcThreshold = Math.Clamp(value / 100, 0, 1)); }
    public bool WheelspinEnabled { get => S.WheelspinEnabled; set => Mod(() => S.WheelspinEnabled = value); }
    public double WheelspinThreshold { get => Math.Round(S.WheelspinThreshold, 2); set => Mod(() => S.WheelspinThreshold = Math.Clamp(value, 0.05, 5)); }
}

public sealed class ClutchMotorViewModel : MotorViewModelBase
{
    public ClutchMotorViewModel(AppCore core)
        : base(core, MotorId.Clutch, "mot.clutch", () => core.Profiles.Active.Haptics.Clutch)
    {
    }

    private ClutchMotorSettings S => Core.Profiles.Active.Haptics.Clutch;

    public double BitePointPct { get => Pct(S.BitePoint); set => Mod(() => S.BitePoint = Math.Clamp(value / 100, 0, 1)); }
    public double BiteWidthPct { get => Pct(S.BiteWidth); set => Mod(() => S.BiteWidth = Math.Clamp(value / 100, 0.01, 0.5)); }
    public bool FullPressEnabled { get => S.FullPressEnabled; set => Mod(() => S.FullPressEnabled = value); }
    public double FullPressThresholdPct { get => Pct(S.FullPressThreshold); set => Mod(() => S.FullPressThreshold = Math.Clamp(value / 100, 0.5, 1)); }
    public double FullPressIntensity { get => Math.Round(S.FullPressIntensity); set => Mod(() => S.FullPressIntensity = Math.Clamp(value, 0, 100)); }
    public bool ShiftPulseEnabled { get => S.ShiftPulseEnabled; set => Mod(() => S.ShiftPulseEnabled = value); }
    public double ShiftPulseMs { get => Math.Round(S.ShiftPulseMs); set => Mod(() => S.ShiftPulseMs = Math.Clamp(value, 20, 500)); }
}

/// <summary>Seite der drei Vibrationsmotoren.</summary>
public sealed class MotorsViewModel : PageViewModel
{
    private readonly AppCore _core;

    public MotorsViewModel(AppCore core)
    {
        _core = core;
        Brake = new BrakeMotorViewModel(core);
        Gas = new GasMotorViewModel(core);
        Clutch = new ClutchMotorViewModel(core);
        StopTestsCommand = new RelayCommand(() => _core.Haptics.StopTests());
    }

    public override string TitleKey => "nav.motors";

    public BrakeMotorViewModel Brake { get; }
    public GasMotorViewModel Gas { get; }
    public ClutchMotorViewModel Clutch { get; }
    public ICommand StopTestsCommand { get; }

    private HapticSettings H => _core.Profiles.Active.Haptics;

    public bool MasterEnabled
    {
        get => H.MasterEnabled;
        set
        {
            H.MasterEnabled = value;
            _core.NotifyProfileEdited();
            Raise();
        }
    }

    public double GlobalMax
    {
        get => Math.Round(H.GlobalMaxIntensity);
        set
        {
            H.GlobalMaxIntensity = Math.Clamp(value, 0, 100);
            _core.NotifyProfileEdited();
            Raise();
        }
    }

    public override void Refresh(PedalSnapshot s)
    {
        Brake.Update(s, s.MotorBrake, true);
        Gas.Update(s, s.MotorGas, true);
        Clutch.Update(s, s.MotorClutch, s.ClutchPresent && _core.Profiles.Active.ClutchEnabled);
    }

    public override void OnProfileChanged()
    {
        Brake.Reload();
        Gas.Reload();
        Clutch.Reload();
        Raise(nameof(MasterEnabled));
        Raise(nameof(GlobalMax));
    }

    public override void OnHidden() => _core.Haptics.StopTests();

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        Brake.LanguageChanged();
        Gas.LanguageChanged();
        Clutch.LanguageChanged();
    }
}
