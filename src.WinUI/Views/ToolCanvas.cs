using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices;
using WinRT;

namespace SnipIt.Views;
internal sealed class ToolCanvas : Canvas
{
    internal unsafe InputCursor SetCaptureCursor()
    {
        using var nativeCursor = SnipIt.Utils.CapturePointer.Create();
        using var factory = ActivationFactory.Get("Microsoft.UI.Input.InputCursor",
            new Guid("ac6f5065-90c4-46ce-beb7-05e138e54117"));
        // IInputCursorStaticsInterop extends IInspectable, whose ABI has six entries.
        var vtable = *(nint**)factory.ThisPtr;
        var fromHandle = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)vtable[6];
        nint result = 0;
        Marshal.ThrowExceptionForHR(fromHandle(factory.ThisPtr, nativeCursor.DangerousGetHandle(), &result));
        try
        {
            var cursor = MarshalInspectable<InputCursor>.FromAbi(result);
            ProtectedCursor = cursor;
            return cursor;
        }
        finally
        {
            Marshal.Release(result);
        }
    }

    private InputSystemCursorShape? currentToolCursor;

    internal void SetToolCursor(InputSystemCursorShape shape)
    {
        if (currentToolCursor == shape) return;
        ProtectedCursor = InputSystemCursor.Create(shape);
        currentToolCursor = shape;
    }

    internal void SetToolCursor(string tool) => SetToolCursor(tool switch
    {
        "Text" => InputSystemCursorShape.IBeam,
        "Select" => InputSystemCursorShape.Arrow,
        _ => InputSystemCursorShape.Cross
    });
}
