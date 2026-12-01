using Avalonia;
using Avalonia.Controls;

namespace SnipIt.Desktop;

// Notices for the user: toasts at the bottom of the canvas, or a small window of their own while the editor is hidden.
internal sealed partial class EditorWindow
{
    private NoticeWindow? notices;

    internal ToastHost ToastArea => Toasts;
    internal NoticeWindow? NoticeArea => notices;

    internal Toast Notify(ToastKind kind, string text, IReadOnlyList<ToastAction>? actions = null, bool keep = false)
    {
        var message = UiLanguage.Get(text);
        var localized = actions?.Select(action => new ToastAction(UiLanguage.Get(action.Label), action.Invoke)).ToArray();
        if (IsVisible && WindowState != WindowState.Minimized)
            return Toasts.Show(kind, message, localized, keep);

        notices ??= new NoticeWindow();
        notices.Notify(CardScreen(), kind, message, localized, keep);
        return notices.Host.Toasts[^1];
    }

    private void ShowSuccess(string text, IReadOnlyList<ToastAction>? actions = null) => Notify(ToastKind.Success, text, actions);

    private void ShowInfo(string text) => Notify(ToastKind.Info, text);

    private void ShowError(string text, IReadOnlyList<ToastAction>? actions = null) => Notify(ToastKind.Error, text, actions);

    // The raw exception goes to the log; the person sees a sentence.
    private void ShowError(string context, Exception exception, IReadOnlyList<ToastAction>? actions = null)
    {
        ErrorLog.Write(context, exception);
        Notify(ToastKind.Error, ErrorText.General(exception), actions);
    }

    private void ShowSaved(string? path, string name)
    {
        var actions = path is null ? null : new[] { new ToastAction("Open folder", () => RevealFile(path)) };
        ShowSuccess(string.Format(UiLanguage.Get("Saved: {0}"), name), actions);
    }

    private void RevealFile(string path)
    {
        try { FileReveal.Show(path); }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            ShowError("Could not open the folder.");
        }
    }

    private void CloseNotices()
    {
        notices?.Host.Clear();
        notices?.Close();
        notices = null;
    }
}
