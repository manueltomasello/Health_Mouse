// Mouse Stabilizer - tremor and dyskinesia filter for mouse input on Windows
// Copyright (C) 2026 Manuel Tomasello
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later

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
