using MouseStabilizer.Windows.NativeMethods;

namespace MouseStabilizer.Windows.Hooks;

public sealed class EmergencyHotKey : IDisposable
{
    public const int HotKeyId = 0x4D53;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint VK_F9 = 0x78;

    private readonly IntPtr _windowHandle;

    public event EventHandler? Activated;

    public EmergencyHotKey(IntPtr windowHandle)
    {
        _windowHandle = windowHandle;
        if (!NativeMethods.NativeMethods.RegisterHotKey(windowHandle, HotKeyId, MOD_ALT | MOD_CONTROL, VK_F9))
            throw new InvalidOperationException("Unable to register Ctrl+Alt+F9 emergency hotkey.");
    }

    public void ProcessMessage(int message, IntPtr wParam)
    {
        if (message == NativeMethods.NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotKeyId)
            Activated?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        NativeMethods.NativeMethods.UnregisterHotKey(_windowHandle, HotKeyId);
        GC.SuppressFinalize(this);
    }
}
