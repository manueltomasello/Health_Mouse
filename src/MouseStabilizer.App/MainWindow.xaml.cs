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

using System.Windows;
using System.Windows.Interop;
using MouseStabilizer.App.ViewModels;

namespace MouseStabilizer.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private HwndSourceHook? _messageHook;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        if (source is null)
            throw new InvalidOperationException("Unable to initialize the native window source.");

        _messageHook = WndProc;
        source.AddHook(_messageHook);
        _viewModel.AttachToWindow(source.Handle);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        _viewModel.ProcessWindowMessage(msg, wParam);
        return IntPtr.Zero;
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_messageHook is not null)
            HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.RemoveHook(_messageHook);
        _viewModel.Dispose();
        base.OnClosed(e);
    }
}