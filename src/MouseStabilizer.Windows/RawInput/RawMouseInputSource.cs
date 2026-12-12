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

using System.Runtime.InteropServices;
using System.Windows.Interop;
using MouseStabilizer.Core.Interfaces;
using MouseStabilizer.Core.Models;
using MouseStabilizer.Windows.NativeMethods;

namespace MouseStabilizer.Windows.RawInput;

public sealed class RawMouseInputSource : IRawMouseSource
{
    public const ulong StabilizerExtraInfo = 0x4D535446;

    private HwndSourceHook? _hook;
    private IntPtr _windowHandle;

    public event EventHandler<MotionFrame>? MotionReceived;

    public void Start(IntPtr windowHandle)
    {
        Stop();
        _windowHandle = windowHandle;

        var source = HwndSource.FromHwnd(windowHandle);
        if (source is null)
            throw new InvalidOperationException("The WPF window is not initialized.");

        _hook = WndProc;
        source.AddHook(_hook);

        var devices = new[]
        {
            new NativeMethods.NativeMethods.RAWINPUTDEVICE
            {
                usUsagePage = 0x01,
                usUsage = 0x02,
                dwFlags = NativeMethods.NativeMethods.RIDEV_INPUTSINK,
                hwndTarget = windowHandle
            }
        };

        if (!NativeMethods.NativeMethods.RegisterRawInputDevices(devices, 1,
                (uint)Marshal.SizeOf<NativeMethods.NativeMethods.RAWINPUTDEVICE>()))
            throw new InvalidOperationException("Windows Raw Input registration failed.");
    }

    public void Stop()
    {
        if (_windowHandle != IntPtr.Zero)
        {
            var devices = new[]
            {
                new NativeMethods.NativeMethods.RAWINPUTDEVICE
                {
                    usUsagePage = 0x01,
                    usUsage = 0x02,
                    dwFlags = 0x00000001,
                    hwndTarget = IntPtr.Zero
                }
            };
            NativeMethods.NativeMethods.RegisterRawInputDevices(devices, 1,
                (uint)Marshal.SizeOf<NativeMethods.NativeMethods.RAWINPUTDEVICE>());

            var source = HwndSource.FromHwnd(_windowHandle);
            if (source is not null && _hook is not null)
                source.RemoveHook(_hook);
        }

        _hook = null;
        _windowHandle = IntPtr.Zero;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != NativeMethods.NativeMethods.WM_INPUT)
            return IntPtr.Zero;

        uint size = 0;
        uint headerSize = (uint)Marshal.SizeOf<NativeMethods.NativeMethods.RAWINPUTHEADER>();
        NativeMethods.NativeMethods.GetRawInputData(lParam, NativeMethods.NativeMethods.RID_INPUT,
            IntPtr.Zero, ref size, headerSize);
        if (size == 0)
            return IntPtr.Zero;

        IntPtr buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (NativeMethods.NativeMethods.GetRawInputData(lParam, NativeMethods.NativeMethods.RID_INPUT,
                    buffer, ref size, headerSize) != size)
                return IntPtr.Zero;

            var input = Marshal.PtrToStructure<NativeMethods.NativeMethods.RAWINPUT>(buffer);
            if (input.header.dwType == NativeMethods.NativeMethods.RIM_TYPEMOUSE)
        {
            if ((ulong)input.mouse.ulExtraInformation == StabilizerExtraInfo)
                return IntPtr.Zero;

            if (input.mouse.lLastX != 0 || input.mouse.lLastY != 0)
            {
                MotionReceived?.Invoke(this, new MotionFrame(
                    input.mouse.lLastX,
                    input.mouse.lLastY,
                    (long)(System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency)));
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return IntPtr.Zero;
    }
}
