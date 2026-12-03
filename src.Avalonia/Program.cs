using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using SnipIt.Services;

namespace SnipIt.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (OperatingSystem.IsWindows() && args.Length > 0 && args[0] == "--apply-update")
        {
            UpdateInstaller.RunHelperAsync(args).GetAwaiter().GetResult();
            return;
        }
        using var instance = OperatingSystem.IsWindows() ? new SingleInstance() : null;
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

        var restarting = !OperatingSystem.IsWindows() && PortableUpdateInstaller.IsRestart;
        using var portableInstance = OperatingSystem.IsWindows() ? null : new PortableSingleInstance(DesktopPreferences.Storage, restarting);
        if (portableInstance is { IsPrimary: false })
        {
            if (!restarting)
                portableInstance.ActivateExisting(args.FirstOrDefault());
            return;
        }
        if (!OperatingSystem.IsWindows() && !restarting && PortableUpdateInstaller.IsRestartPending())
            return;
        portableInstance?.Listen(path => Dispatcher.UIThread.Post(async () =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime
                { MainWindow: EditorWindow editor })
                await editor.ActivateExistingAsync(path);
        }));

        var builder = AppBuilder.Configure<App>().UsePlatformDetect();
        if (OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
            && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            builder = builder.UseWayland();

        builder.StartWithClassicDesktopLifetime(args);
    }
}

internal sealed partial class App : Application
{
    private bool quitting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var editor = new EditorWindow(desktop.Args?.FirstOrDefault());
            desktop.MainWindow = editor;
            editor.Opened += (_, _) =>
            {
                if (!OperatingSystem.IsWindows())
                    PortableUpdateInstaller.ReportStarted();
            };
            editor.ExitApplication = () =>
            {
                quitting = true;
                desktop.Shutdown();
            };
            if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
                InstallTray(desktop, editor);
            else if (OperatingSystem.IsLinux())
            {
                editor.Closing += (_, args) =>
                {
                    if (!quitting && editor.HasPinnedImages && desktop.ShutdownMode != ShutdownMode.OnExplicitShutdown &&
                        args.CloseReason == WindowCloseReason.WindowClosing)
                    {
                        args.Cancel = true;
                        editor.Hide();
                    }
                };
                editor.LastPinClosed += () =>
                {
                    if (!quitting && !editor.IsVisible && desktop.ShutdownMode != ShutdownMode.OnExplicitShutdown)
                        editor.Close();
                };
                _ = InstallLinuxTrayAsync(desktop, editor);
            }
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
        var menuLabels = new Dictionary<NativeMenuItem, string>();
        void Add(string title, Action action)
        {
            var item = new NativeMenuItem(UiLanguage.Get(title));
            menuLabels.Add(item, title);
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Open SnipIt", editor.ShowEditor);
        Add("Select area", async () => await editor.RunCaptureAsync(CaptureMode.Region, editOnEscape: true));
        Add("Capture and pin", async () => await editor.RunCaptureAsync(CaptureMode.Region, pin: true));
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            Add("Full screen", async () => await editor.RunCaptureAsync(CaptureMode.Desktop));
            Add("Active window", async () => await editor.RunCaptureAsync(CaptureMode.Window));
        }
        if (OperatingSystem.IsWindows())
        {
            Add("Record GIF", async () => await editor.RunCaptureAsync(CaptureMode.Gif));
            Add("Scrolling capture", async () => await editor.RunCaptureAsync(CaptureMode.Scrolling));
        }
        menu.Items.Add(new NativeMenuItemSeparator());
        Add("Paste image", async () => await editor.PasteFromTrayAsync());
        Add("Pin clipboard image", async () => await editor.PinClipboardImageAsync());
        Add("Open last silent capture", editor.OpenLastSilentCapture);
        var silent = new NativeMenuItem(UiLanguage.Get("Silent capture")) { ToggleType = MenuItemToggleType.CheckBox };
        silent.Click += (_, _) => editor.SetSilentCapture(!editor.SilentCapture);
        editor.SilentCaptureChanged += () => silent.IsChecked = editor.SilentCapture;
        silent.IsChecked = editor.SilentCapture;
        menu.Items.Add(silent);
        menuLabels.Add(silent, "Silent capture");
        Add("Close all pinned images", editor.ClosePinnedImages);
        Add("Settings", editor.ShowSettings);
        menu.Items.Add(new NativeMenuItemSeparator());
        Add("Exit SnipIt", () => editor.ExitApplication?.Invoke());
        editor.InterfaceLanguageChanged += () =>
        {
            foreach (var (item, label) in menuLabels)
                item.Header = UiLanguage.Get(label);
        };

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
        if (editor.StartInTray && desktop.Args is not { Length: > 0 })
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
