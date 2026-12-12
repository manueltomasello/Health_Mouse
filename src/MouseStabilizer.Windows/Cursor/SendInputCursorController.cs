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
