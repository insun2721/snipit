namespace SnipIt.Desktop;

// What happens once a capture is finished. QuickCard is the default, so it must stay the first value.
internal enum AfterCaptureAction
{
    QuickCard,
    OpenEditor,
    CopyOnly
}
