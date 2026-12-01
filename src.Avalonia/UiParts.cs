using Avalonia;
using Avalonia.Controls;
using ShapePath = Avalonia.Controls.Shapes.Path;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace SnipIt.Desktop;

// Helpers for controls built in code so they follow the active theme like the XAML ones.
internal static class UiParts
{
    internal static T Themed<T>(this T element, AvaloniaProperty property, string resourceKey) where T : AvaloniaObject
    {
        element[!property] = new DynamicResourceExtension(resourceKey);
        return element;
    }

    internal static ShapePath Icon(string resourceKey, params string[] classes)
    {
        var icon = new ShapePath { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.Classes.Add("lineIcon");
        foreach (var name in classes)
            icon.Classes.Add(name);
        return icon.Themed(ShapePath.DataProperty, resourceKey);
    }
}
