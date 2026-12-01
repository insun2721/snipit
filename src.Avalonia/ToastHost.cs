using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;

namespace SnipIt.Desktop;

internal enum ToastKind
{
    Success,
    Info,
    Error
}

internal sealed record ToastAction(string Label, Action Invoke);

internal sealed class Toast
{
    internal required ToastKind Kind { get; init; }
    internal required string Message { get; init; }
    internal required IReadOnlyList<ToastAction> Actions { get; init; }
    internal required Control View { get; init; }
    internal IDisposable? Timer { get; set; }
    internal ToastHost? Host { get; set; }

    internal void Dismiss() => Host?.Remove(this);
}

// Notices at the bottom center of the canvas. Success and info close by themselves, errors stay until closed.
internal sealed class ToastHost : StackPanel
{
    internal const int MaxToasts = 3;
    internal const int MaxActions = 2;
    internal static readonly TimeSpan SuccessLifetime = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan InfoLifetime = TimeSpan.FromSeconds(4);
    // A notice with buttons needs time to be read and used.
    internal static readonly TimeSpan ActionLifetime = TimeSpan.FromSeconds(6);

    private readonly List<Toast> toasts = [];

    internal IReadOnlyList<Toast> Toasts => toasts;
    internal event Action? Changed;

    public ToastHost()
    {
        Orientation = Orientation.Vertical;
        Spacing = 6;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(12, 0, 12, 12);
    }

    internal static TimeSpan? DefaultLifetime(ToastKind kind, bool hasActions) => kind switch
    {
        ToastKind.Error => null,
        _ when hasActions => ActionLifetime,
        ToastKind.Success => SuccessLifetime,
        _ => InfoLifetime
    };

    // keep: stays until dismissed in code or by the user (progress notices).
    internal Toast Show(ToastKind kind, string message, IReadOnlyList<ToastAction>? actions = null, bool keep = false)
    {
        var buttons = (actions ?? []).Take(MaxActions).ToArray();
        // The same notice again replaces the earlier one instead of piling up.
        foreach (var same in toasts.Where(toast => toast.Kind == kind && toast.Message == message).ToArray())
            Remove(same);
        while (toasts.Count >= MaxToasts)
            Remove(toasts.FirstOrDefault(toast => toast.Kind != ToastKind.Error) ?? toasts[0]);

        Toast? created = null;
        var view = BuildView(kind, message, buttons, () => created?.Dismiss());
        created = new Toast { Kind = kind, Message = message, Actions = buttons, View = view, Host = this };
        toasts.Add(created);
        Children.Add(view);
        Changed?.Invoke();
        if (!keep && DefaultLifetime(kind, buttons.Length > 0) is { } lifetime)
        {
            var toast = created;
            created.Timer = UiTimer.Schedule(lifetime, () => Remove(toast));
        }
        return created;
    }

    internal void Remove(Toast toast)
    {
        if (!toasts.Remove(toast))
            return;
        toast.Timer?.Dispose();
        toast.Timer = null;
        Children.Remove(toast.View);
        Changed?.Invoke();
    }

    internal void Clear()
    {
        foreach (var toast in toasts.ToArray())
            Remove(toast);
    }

    // Test access: the close and action buttons of one notice.
    internal static IReadOnlyList<Button> ButtonsOf(Toast toast) =>
        ((Border)toast.View).GetLogicalDescendants().OfType<Button>().ToArray();

    private static Border BuildView(ToastKind kind, string message, ToastAction[] actions, Action dismiss)
    {
        var (icon, iconClass) = kind switch
        {
            ToastKind.Success => ("CheckIcon", "success"),
            ToastKind.Error => ("WarningIcon", "danger"),
            _ => ("InfoIcon", "accent")
        };
        var text = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10,
            Children = { UiParts.Icon(icon, iconClass), text } };
        foreach (var action in actions)
        {
            var button = new Button { Content = action.Label, Classes = { "quick" }, VerticalAlignment = VerticalAlignment.Center };
            var invoke = action.Invoke;
            button.Click += (_, _) =>
            {
                dismiss();
                invoke();
            };
            row.Children.Add(button);
        }
        if (kind != ToastKind.Success)
        {
            var close = new Button { Classes = { "quickIcon" }, VerticalAlignment = VerticalAlignment.Center,
                Content = UiParts.Icon("CloseIcon") };
            AutomationProperties.SetName(close, UiLanguage.Get("Close"));
            ToolTip.SetTip(close, UiLanguage.Get("Close"));
            close.Click += (_, _) => dismiss();
            row.Children.Add(close);
        }
        var border = new Border { Classes = { "overlayCard" }, Padding = new Thickness(14, 9), Child = row,
            CornerRadius = new CornerRadius(10) };
        AutomationProperties.SetLiveSetting(border, kind == ToastKind.Error ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        AutomationProperties.SetName(border, message);
        return border;
    }
}
