using System.Runtime.InteropServices;
using MouseStabilizer.Core.Interfaces;
using MouseStabilizer.Windows.NativeMethods;
using MouseStabilizer.Windows.RawInput;

namespace MouseStabilizer.Windows.Cursor;

public sealed class SendInputCursorController : ICursorController
{
    private const uint INPUT_MOUSE = 0;
    private const uint MOUSEMOVE = 0x0001;

    public void MoveRelative(double deltaX, double deltaY)
    {
        if (Math.Abs(deltaX) < 0.01 && Math.Abs(deltaY) < 0.01)
            return;

        int x = (int)Math.Round(deltaX);
        int y = (int)Math.Round(deltaY);
        if (x == 0 && y == 0)
            return;

        var input = new NativeMethods.NativeMethods.INPUT
        {
            type = INPUT_MOUSE,
            union = new NativeMethods.NativeMethods.INPUTUNION
            {
                mi = new NativeMethods.NativeMethods.MOUSEINPUT
                {
                    dx = x,
                    dy = y,
                    mouseData = 0,
                    dwFlags = MOUSEMOVE,
                    time = 0,
                    dwExtraInfo = new UIntPtr(RawMouseInputSource.StabilizerExtraInfo)
                }
            }
        };

        NativeMethods.NativeMethods.SendInput(1, new[] { input }, Marshal.SizeOf<NativeMethods.NativeMethods.INPUT>());
    }

    public void Stop()
    {
        // SendInput is stateless for relative movement; there is no queued stabilization device to stop.
        // This method intentionally provides the controller's immediate no-output operation point.
    }
}
