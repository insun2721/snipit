using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace SnipIt.Desktop;

internal sealed record HomeMode(CaptureMode Mode, string Label, string IconKey, string Shortcut);

internal sealed partial class HomeView : UserControl
{
    internal const int RecentLimit = 8;

    internal event Action<CaptureMode>? CaptureRequested;
    internal event Action<CaptureHistory.Entry>? OpenRequested;

    internal int ModeCardCount => ModeCards.Children.Count;
    internal int RecentCount => RecentGrid.Children.Count;

    public HomeView() => InitializeComponent();

    internal void SetHint(string text) => HintText.Text = text;

    internal void SetModes(IReadOnlyList<HomeMode> modes)
    {
        ModeCards.Children.Clear();
        foreach (var info in modes)
        {
            var tile = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), HorizontalAlignment = HorizontalAlignment.Center,
                Child = UiParts.Icon(info.IconKey, "accent") }.Themed(Border.BackgroundProperty, "AccentWashBrush");
            var label = UiLanguage.Get(info.Label);
            var content = new StackPanel { Spacing = 8, Children = { tile,
                new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center } } };
            if (info.Shortcut.Length > 0)
            {
                content.Children.Add(new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 2), HorizontalAlignment = HorizontalAlignment.Center,
                    Child = new TextBlock { Text = info.Shortcut, FontSize = 12, Classes = { "muted" } } }.Themed(Border.BackgroundProperty, "SurfaceSoftBrush"));
            }
            var card = new Button { Classes = { "modeCard" }, Content = content };
            AutomationProperties.SetName(card, label);
            var mode = info.Mode;
            card.Click += (_, _) => CaptureRequested?.Invoke(mode);
            ModeCards.Children.Add(card);
        }
    }

    internal void SetRecent(IReadOnlyList<CaptureHistory.Entry> entries)
    {
        RecentGrid.Children.Clear();
        foreach (var entry in entries.Take(RecentLimit))
        {
            var card = new Button { Classes = { "recentCard" }, Content = new CaptureHistoryThumbnail { Stretch = Stretch.Uniform, DataContext = entry } };
            card.Click += (_, _) => OpenRequested?.Invoke(entry);
            RecentGrid.Children.Add(card);
        }
        RecentSection.IsVisible = RecentGrid.Children.Count > 0;
    }
}
