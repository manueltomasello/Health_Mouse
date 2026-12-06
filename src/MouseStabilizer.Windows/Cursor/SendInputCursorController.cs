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

    public void MoveStabilized(double originalX, double originalY, double filteredX, double filteredY)
    {
        if (!NativeMethods.NativeMethods.GetCursorPos(out var position))
            return;

        int targetX = position.X - (int)Math.Round(originalX) + (int)Math.Round(filteredX);
        int targetY = position.Y - (int)Math.Round(originalY) + (int)Math.Round(filteredY);

        NativeMethods.NativeMethods.SetCursorPos(targetX, targetY);
    }

    public void Stop()
    {
        // SendInput and SetCursorPos are stateless; disabling stabilization prevents further output.
    }
}
