using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using SnipIt.Services;

namespace SnipIt.Desktop;

internal static class Program
{
    // "Delayed capture" submenu of the tray: 3, 5 and 10 seconds; null where delayed capture is not offered.
    internal static NativeMenuItem? DelayedCaptureMenu(EditorWindow editor)
    {
        if (!editor.DelayedCaptureAvailable)
            return null;
        var submenu = new NativeMenu();
        foreach (var seconds in DelayedCapture.Seconds)
        {
            var item = new NativeMenuItem(DelayedCapture.TrayText(seconds));
            var chosen = seconds;
            item.Click += async (_, _) => await editor.RunDelayedCaptureAsync(chosen, editOnEscape: true);
            submenu.Items.Add(item);
        }
        return new NativeMenuItem(UiLanguage.Get("Delayed capture")) { Menu = submenu };
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (OperatingSystem.IsWindows() && args.Length > 0 && args[0] == "--apply-update")
        {
            UpdateInstaller.RunHelperAsync(args).GetAwaiter().GetResult();
            return;
        }
        args = AppRestart.Prepare(args);
        using var instance = OperatingSystem.IsWindows() ? AppRestart.Acquire(() => new SingleInstance(), found => found.IsPrimary, AppRestart.Restarted) : null;
        if (instance is { IsPrimary: false })
        {
            instance.ActivateExisting();
            return;
        }
        instance?.Listen(() => Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
                { MainWindow: EditorWindow editor })
                editor.ShowEditor();
        }));

        var builder = AppBuilder.Configure<App>().UsePlatformDetect();
        if (OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            builder = builder.UseWayland();

        builder.StartWithClassicDesktopLifetime(args);
    }
}

internal sealed class App : Application
{
    private bool quitting;

    public override void Initialize() => AppTheme.Install(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var editor = new EditorWindow(desktop.Args?.FirstOrDefault());
            desktop.MainWindow = editor;
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
                InstallTray(desktop, editor);
            else if (OperatingSystem.IsLinux())
                _ = InstallLinuxTrayAsync(desktop, editor);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private async Task InstallLinuxTrayAsync(IClassicDesktopStyleApplicationLifetime desktop, EditorWindow editor)
    {
        if (await LinuxPortal.HasTrayAsync() && editor.IsVisible)
            InstallTray(desktop, editor);
    }

    private void InstallTray(IClassicDesktopStyleApplicationLifetime desktop, EditorWindow editor)
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var menu = new NativeMenu();
        void Add(string title, Action action)
        {
            var item = new NativeMenuItem(UiLanguage.Get(title));
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Open SnipIt", editor.ShowEditor);
        Add("Select area", async () => await editor.RunCaptureAsync(CaptureMode.Region, editOnEscape: true));
        if (OperatingSystem.IsWindows())
        {
            Add("Full screen", async () => await editor.RunCaptureAsync(CaptureMode.Desktop));
            Add("Active window", async () => await editor.RunCaptureAsync(CaptureMode.Window));
            Add("Record GIF", async () => await editor.RunCaptureAsync(CaptureMode.Gif));
            Add("Scrolling capture", async () => await editor.RunCaptureAsync(CaptureMode.Scrolling));
        }
        if (Program.DelayedCaptureMenu(editor) is { } delayed)
            menu.Items.Add(delayed);
        menu.Items.Add(new NativeMenuItemSeparator());
        Add("Paste image", async () => await editor.PasteFromTrayAsync());
        Add("Open last silent capture", editor.OpenLastSilentCapture);
        var silent = new NativeMenuItem(UiLanguage.Get("Silent capture")) { ToggleType = MenuItemToggleType.CheckBox };
        silent.Click += (_, _) => editor.SetSilentCapture(!editor.SilentCapture);
        editor.SilentCaptureChanged += () => silent.IsChecked = editor.SilentCapture;
        silent.IsChecked = editor.SilentCapture;
        menu.Items.Add(silent);
        Add("Settings", editor.ShowSettings);
        menu.Items.Add(new NativeMenuItemSeparator());
        editor.ExitApplication = () =>
        {
            quitting = true;
            desktop.Shutdown();
        };
        Add("Exit SnipIt", editor.ExitApplication);

        var tray = new TrayIcon { Icon = editor.Icon, ToolTipText = "SnipIt", Menu = menu, IsVisible = true };
        tray.Clicked += (_, _) => editor.ShowEditor();
        TrayIcon.SetIcons(this, new TrayIcons { tray });

        editor.Closing += (_, args) =>
        {
            if (quitting || args.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
                return;
            args.Cancel = true;
            editor.Hide();
        };
        if (editor.StartInTray && !AppRestart.Restarted && desktop.Args is not { Length: > 0 })
        {
            if (editor.IsVisible)
                editor.Hide();
            else
                editor.Opened += StartHidden;
        }
        editor.PropertyChanged += (_, args) =>
        {
            if (args.Property == Window.WindowStateProperty && editor.WindowState == WindowState.Minimized && !editor.IsBusy)
                editor.Hide();
        };

        void StartHidden(object? sender, EventArgs args)
        {
            editor.Opened -= StartHidden;
            Dispatcher.UIThread.Post(editor.Hide);
        }
    }
}
