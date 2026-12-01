using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SkiaSharp;
using ImagePoint = System.Drawing.PointF;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private ImagePoint? inlineTextPoint;
    private static readonly IBrush LightTextField = new SolidColorBrush(Color.FromRgb(249, 251, 254));
    private static readonly IBrush DarkTextField = new SolidColorBrush(Color.FromRgb(37, 50, 69));
    private float InlineTextSize => TextSizePicker.SelectedItem is int size ? size : 28;
    private string? InlineTextFont => TextFontPicker.SelectedIndex > 0 ? TextFontPicker.SelectedItem as string : null;

    private void InitializeInlineText()
    {
        TextSizePicker.ItemsSource = new[] { 8, 10, 12, 14, 16, 18, 20, 24, 28, 32, 36, 48, 64, 72, 96, 120, 144, 180, 240 };
        TextSizePicker.SelectedItem = 28;
        TextFontPicker.SelectionChanged += (_, _) => ApplyInlineTextStyle();
        TextSizePicker.SelectionChanged += (_, _) => UpdateInlineTextPosition();
        TextBoldButton.Click += (_, _) => ApplyInlineTextStyle();
        TextItalicButton.Click += (_, _) => ApplyInlineTextStyle();
        InlineTextInput.PlaceholderText = UiLanguage.Get("Enter text");
        InlineTextInput.KeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Enter or Key.Escape))
                return;
            FinishInlineText(apply: args.Key == Key.Enter);
            Surface.Focus();
            args.Handled = true;
        };
    }

    private void LoadInlineTextFonts()
    {
        if (TextFontPicker.ItemsSource is not null)
            return;
        TextFontPicker.ItemsSource = new[] { UiLanguage.Get("System font") }.Concat(
            SKFontManager.Default.FontFamilies.Order(StringComparer.CurrentCulture)).ToArray();
        TextFontPicker.SelectedIndex = 0;
    }

    private void BeginInlineText(ImagePoint point)
    {
        FinishInlineText(apply: true);
        inlineTextPoint = point;
        InlineTextLayer.IsVisible = true;
        ApplyInlineTextStyle();
        UpdateInlineTextPosition();
        InlineTextInput.Focus();
    }

    private void FinishInlineText(bool apply)
    {
        if (inlineTextPoint is not { } point)
            return;

        var value = InlineTextInput.Text;
        inlineTextPoint = null;
        InlineTextLayer.IsVisible = false;
        InlineTextInput.Text = "";
        if (apply && !string.IsNullOrWhiteSpace(value))
            Surface.InsertText(point, value, Surface.SelectedColor, InlineTextSize, InlineTextFont,
                TextBoldButton.IsChecked == true, TextItalicButton.IsChecked == true);
    }

    private void ApplyInlineTextStyle()
    {
        if (inlineTextPoint is null)
            return;

        var color = Surface.SelectedColor;
        InlineTextInput.Foreground = new SolidColorBrush(color);
        InlineTextInput.Background = 0.213 * color.R + 0.715 * color.G + 0.072 * color.B >= 165
            ? DarkTextField : LightTextField;
        InlineTextInput.FontFamily = InlineTextFont is { } family ? new FontFamily(family) : FontFamily.Default;
        InlineTextInput.FontWeight = TextBoldButton.IsChecked == true ? FontWeight.Bold : FontWeight.Normal;
        InlineTextInput.FontStyle = TextItalicButton.IsChecked == true ? FontStyle.Italic : FontStyle.Normal;
    }

    private void UpdateInlineTextPosition()
    {
        if (inlineTextPoint is not { } point || Surface.GetTextLayout(point) is not { } layout)
            return;

        const double padding = 4;
        var fontSize = Math.Clamp(InlineTextSize * layout.Scale, 14, 54);
        var available = Math.Max(1, Surface.Bounds.Width - 2 * padding);
        var maxWidth = Math.Min(310, available);
        var minWidth = Math.Min(112, maxWidth);
        var width = Math.Clamp(Surface.Bounds.Width - layout.Position.X - padding, minWidth, maxWidth);
        InlineTextInput.FontSize = fontSize;
        InlineTextInput.Width = width;
        Canvas.SetLeft(InlineTextInput, Math.Clamp(layout.Position.X, padding,
            Math.Max(padding, Surface.Bounds.Width - width - padding)));
        Canvas.SetTop(InlineTextInput, Math.Clamp(layout.Position.Y, padding,
            Math.Max(padding, Surface.Bounds.Height - fontSize * 1.3 - 2 * padding)));
    }
}
