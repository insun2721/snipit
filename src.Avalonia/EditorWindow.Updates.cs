using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using SnipIt.Services;

namespace SnipIt.Desktop;

internal sealed partial class EditorWindow
{
    private static readonly HttpClient UpdateHttp = new();
    private static Version CurrentVersion => typeof(EditorWindow).Assembly.GetName().Version
        ?? throw new InvalidOperationException("The build version is unavailable.");
    private bool updateCheckRunning;
    private string? availableUpdateTag;
    private PreparedUpdate? autoDownloadedUpdate;

    private async Task CheckUpdatesInBackgroundAsync(CancellationToken cancellationToken)
    {
        if (updateCheckRunning)
            return;
        updateCheckRunning = true;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(8), cancellationToken);
            while (preferences.CheckUpdates)
            {
                try
                {
                    var release = await new GitHubUpdateClient(UpdateHttp).CheckAsync(CurrentVersion, cancellationToken);
                    if (release is not null)
                    {
                        availableUpdateTag = release.Tag;
                        RefreshUpdateIndicator();
                        if (preferences.AutoDownloadUpdates)
                        {
                            autoDownloadedUpdate = await DownloadUpdateAsync(new GitHubUpdateClient(UpdateHttp), release,
                                null, cancellationToken);
                            RefreshUpdateIndicator();
                        }
                        break;
                    }
                }
                catch (Exception exception) when (exception is HttpRequestException or IOException or OperationCanceledException or
                    UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                await Task.Delay(TimeSpan.FromHours(6), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        finally { updateCheckRunning = false; }
    }

    private void RefreshUpdateIndicator()
    {
        var hasUpdate = availableUpdateTag is not null;
        var label = hasUpdate && autoDownloadedUpdate?.Release.Tag == availableUpdateTag
            ? "Update downloaded" : "Update available";
        var title = hasUpdate ? $"{UiLanguage.Get(label)} ({availableUpdateTag})" : UiLanguage.Get("Check for updates");
        UpdatesItem.Header = title;
        UpdateButton.IsVisible = hasUpdate;
        UpdateButtonLabel.Text = UiLanguage.Get(label);
        ToolTip.SetTip(UpdateButton, title);
        AutomationProperties.SetName(UpdateButton, title);
    }

    private Task ShowUpdatesAsync() => ShowUpdatesAsync(this, message => SetStatus(message), closing.Token);

    private async Task ShowUpdatesAsync(Window owner, Action<string> report, CancellationToken token)
    {
        var client = new GitHubUpdateClient(UpdateHttp);
        report("Checking for SnipIt updates…");
        var release = await client.CheckAsync(CurrentVersion, token);
        token.ThrowIfCancellationRequested();
        availableUpdateTag = release?.Tag;
        RefreshUpdateIndicator();
        if (release is null)
        {
            report("SnipIt is up to date.");
            return;
        }

        report("");
        var notes = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            Text = $"SnipIt {release.Tag}\n\n{release.Notes}" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var download = new Button { Content = "Download and verify", Classes = { "dialogAction" } };
        var bundled = OperatingSystem.IsWindows() ? UpdateInstaller.CanInstall : PortableUpdateInstaller.CanInstall;
        var install = new Button { Content = "Install and restart", Classes = { "dialogAction", "primary" }, IsVisible = bundled, IsEnabled = false };
        var dialog = new Window { Title = UiLanguage.Get("SnipIt update"), Classes = { "secondary" }, Width = 580, Height = 410,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { download, install } };
        var layout = new Grid { Margin = new Thickness(16), RowSpacing = 8,
            RowDefinitions = new RowDefinitions("*,Auto,Auto"), Children = { notes, status, actions } };
        Grid.SetRow(status, 1);
        Grid.SetRow(actions, 2);
        dialog.Content = layout;
        UiLanguage.Apply(dialog);
        var installing = false;
        dialog.Closing += (_, args) => args.Cancel = installing;

        if (Surface.Document?.CanUndo == true && (!preferences.CaptureHistory || historyEntry is null))
            status.Text = UiLanguage.Get("Save any edits you want to keep before restarting SnipIt.");

        var ready = autoDownloadedUpdate is { } cached && cached.Release.Tag == release.Tag && File.Exists(cached.Path)
            ? cached : null;
        if (ready is not null)
        {
            download.IsEnabled = false;
            install.IsEnabled = bundled;
            status.Text = DownloadStatus(ready, bundled);
        }
        using var dialogClosing = CancellationTokenSource.CreateLinkedTokenSource(token);
        dialog.Closed += (_, _) => dialogClosing.Cancel();
        download.Click += async (_, _) =>
        {
            download.IsEnabled = false;
            try
            {
                ready = await DownloadUpdateAsync(client, release,
                    new Progress<int>(percent => status.Text = UiLanguage.Format("Downloading {0}%", percent)), dialogClosing.Token);
                status.Text = DownloadStatus(ready, bundled);
                install.IsEnabled = bundled;
            }
            catch (OperationCanceledException) when (dialogClosing.IsCancellationRequested) { }
            catch (Exception exception) { status.Text = exception.Message; download.IsEnabled = true; }
        };
        install.Click += async (_, _) =>
        {
            if (ready is null || ExitApplication is null)
                return;
            install.IsEnabled = false;
            installing = true;
            status.Text = UiLanguage.Get("Preparing the update…");
            try
            {
                SaveCurrentHistory();
                if (OperatingSystem.IsWindows())
                    await UpdateInstaller.StartHelperAsync(ready);
                else
                    await PortableUpdateInstaller.StartHelperAsync(ready, token);
                installing = false;
                ExitApplication();
            }
            catch (Exception exception)
            {
                installing = false;
                status.Text = exception.Message;
                install.IsEnabled = true;
            }
        };
        await dialog.ShowDialog(owner);
    }

    private string DownloadStatus(PreparedUpdate update, bool canInstall)
    {
        if (!canInstall)
            return $"{UiLanguage.Get("Verified download:")} {update.Path}";
        var verified = UiLanguage.Get("Download and checksum verified.");
        return Surface.Document?.CanUndo == true && (!preferences.CaptureHistory || historyEntry is null)
            ? $"{verified}\n{UiLanguage.Get("Save any edits you want to keep before restarting SnipIt.")}"
            : verified;
    }

    private static Task<PreparedUpdate> DownloadUpdateAsync(GitHubUpdateClient client, UpdateRelease release,
        IProgress<int>? progress, CancellationToken token)
    {
        var directory = Path.Combine(DesktopPreferences.Storage, "Updates", Guid.NewGuid().ToString("N"));
        return client.DownloadAsync(release, directory, progress, token);
    }
}
