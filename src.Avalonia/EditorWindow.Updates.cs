using Avalonia;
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
                        ShowUpdateAvailable(release.Tag, downloaded: false);
                        if (preferences.AutoDownloadUpdates)
                        {
                            autoDownloadedUpdate = await DownloadUpdateAsync(new GitHubUpdateClient(UpdateHttp), release,
                                null, cancellationToken);
                            ShowUpdateAvailable(release.Tag, downloaded: true);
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

    private void ShowUpdateAvailable(string tag, bool downloaded)
    {
        UpdateButton.Content = UiLanguage.Get(downloaded ? "Update ready" : "Update");
        ToolTip.SetTip(UpdateButton, $"{UiLanguage.Get(downloaded ? "Update downloaded" : "Update available")} ({tag})");
        UpdateButton.IsVisible = true;
    }

    private async Task ShowUpdatesAsync()
    {
        var token = closing.Token;
        var client = new GitHubUpdateClient(UpdateHttp);
        var checking = Notify(ToastKind.Info, "Checking for SnipIt Avalonia updates…", keep: true);
        UpdateRelease? release;
        try { release = await client.CheckAsync(CurrentVersion, token); }
        finally { checking.Dismiss(); }
        if (release is null)
        {
            ShowInfo("No newer Avalonia release is available.");
            return;
        }

        var notes = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            Text = $"SnipIt Avalonia {release.Tag}\n\n{release.Notes}" };
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var download = new Button { Content = "Download and verify" };
        var bundled = UpdateInstaller.CanInstall;
        var install = new Button { Content = "Install and restart", IsVisible = bundled, IsEnabled = false };
        var dialog = new Window { Title = "SnipIt update", Classes = { "themed" }, Width = 580, Height = 410,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { download, install } };
        var layout = new Grid { Margin = new Thickness(16), RowSpacing = 8,
            RowDefinitions = new RowDefinitions("*,Auto,Auto"), Children = { notes, status, actions } };
        Grid.SetRow(status, 1);
        Grid.SetRow(actions, 2);
        dialog.Content = layout;

        var ready = autoDownloadedUpdate is { } cached && cached.Release.Tag == release.Tag && File.Exists(cached.Path)
            ? cached : null;
        if (ready is not null)
        {
            download.IsEnabled = false;
            install.IsEnabled = bundled;
            status.Text = bundled ? "Download and checksum verified." : $"Verified download at {ready.Path}";
        }
        using var dialogClosing = CancellationTokenSource.CreateLinkedTokenSource(token);
        dialog.Closed += (_, _) => dialogClosing.Cancel();
        download.Click += async (_, _) =>
        {
            download.IsEnabled = false;
            try
            {
                ready = await DownloadUpdateAsync(client, release,
                    new Progress<int>(percent => status.Text = $"Downloading {percent}%"), dialogClosing.Token);
                status.Text = bundled ? "Download and checksum verified." : $"Verified download at {ready.Path}";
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
            try
            {
                SaveCurrentHistory();
                await UpdateInstaller.StartHelperAsync(ready);
                ExitApplication();
            }
            catch (Exception exception) { status.Text = exception.Message; install.IsEnabled = true; }
        };
        await dialog.ShowDialog(this);
    }

    private static Task<PreparedUpdate> DownloadUpdateAsync(GitHubUpdateClient client, UpdateRelease release,
        IProgress<int>? progress, CancellationToken token)
    {
        var directory = Path.Combine(DesktopPreferences.Storage, "Updates", Guid.NewGuid().ToString("N"));
        return client.DownloadAsync(release, directory, progress, token);
    }
}
