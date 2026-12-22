using SimPedals.Core.Localization;
using SimPedals.Core.Services;

namespace SimPedals.App.ViewModels;

/// <summary>Basis jeder Seite der Hauptnavigation.</summary>
public abstract class PageViewModel : ObservableObject
{
    private bool _isSelected;

    /// <summary>Lokalisierungsschluessel des Seitentitels.</summary>
    public abstract string TitleKey { get; }

    public string Title => Loc.Instance.T(TitleKey);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!Set(ref _isSelected, value)) return;
            if (value) Selected?.Invoke(this);
        }
    }

    internal event Action<PageViewModel>? Selected;

    /// <summary>Wird ca. 30x pro Sekunde fuer die sichtbare Seite aufgerufen (UI-Thread).</summary>
    public virtual void Refresh(PedalSnapshot snapshot)
    {
    }

    public virtual void OnShown()
    {
    }

    public virtual void OnHidden()
    {
    }

    /// <summary>Das aktive Profil wurde gewechselt oder von aussen geaendert: Anzeige neu aus dem Profil lesen.</summary>
    public virtual void OnProfileChanged()
    {
    }

    public virtual void OnLanguageChanged() => Raise(nameof(Title));
}
