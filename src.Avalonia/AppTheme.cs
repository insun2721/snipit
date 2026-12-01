using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace SnipIt.Desktop;

internal static class AppTheme
{
    internal const string Auto = "System";
    internal const string Light = "Light";
    internal const string Dark = "Dark";
    internal static readonly string[] Choices = [Auto, Light, Dark];

    internal static string Normalize(string? name) =>
        Choices.FirstOrDefault(choice => string.Equals(choice, name, StringComparison.OrdinalIgnoreCase)) ?? Auto;

    internal static int IndexOf(string? name) => Array.IndexOf(Choices, Normalize(name));

    internal static ThemeVariant ToVariant(string? name) => Normalize(name) switch
    {
        Light => ThemeVariant.Light,
        Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default
    };

    internal static void Install(Application application)
    {
        var baseUri = new Uri("avares://SnipIt-Avalonia/");
        application.Styles.Add(new FluentTheme());
        application.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri) { Source = new Uri("Theme.axaml", UriKind.Relative) });
        application.Resources.MergedDictionaries.Add(new ResourceInclude(baseUri) { Source = new Uri("Icons.axaml", UriKind.Relative) });
        application.Styles.Add(new StyleInclude(baseUri) { Source = new Uri("ThemeStyles.axaml", UriKind.Relative) });
    }

    internal static void Bind(StyledElement target, AvaloniaProperty property, string resourceKey) =>
        target.Bind(property, target.GetResourceObservable(resourceKey));

    internal static void Apply(string? name)
    {
        if (Application.Current is { } application)
            application.RequestedThemeVariant = ToVariant(name);
    }
}
