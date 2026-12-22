using System.Windows.Data;
using System.Windows.Markup;
using SimPedals.Core.Localization;

namespace SimPedals.App.Wpf;

/// <summary>
/// Lokalisierter Text in XAML: <c>Text="{l:L dashboard.title}"</c>. Aktualisiert sich beim Sprachwechsel.
/// Schluessel duerfen weder Komma noch Klammern enthalten.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LExtension : MarkupExtension
{
    public LExtension()
    {
    }

    public LExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]")
        {
            Source = Loc.Instance,
            Mode = BindingMode.OneWay,
        };
        return binding.ProvideValue(serviceProvider);
    }
}
