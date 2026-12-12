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

using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseStabilizer.Core.Algorithms;
using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Windows.Hooks;

/// <summary>
/// Intercetta il mouse fisico con un hook WH_MOUSE_LL:
///  - i movimenti fisici vengono BLOCCATI (il callback restituisce 1) e passati al filtro;
///  - un thread di uscita (~250 Hz) posiziona il cursore sulla posizione filtrata con SetCursorPos;
///  - click e rotella passano invariati (cadono dove si trova il cursore filtrato).
///
/// Sicurezza (fail-safe verso il mouse normale):
///  - se il thread di uscita non aggiorna da più di 250 ms, l'hook lascia passare il movimento;
///  - gli eventi iniettati (touchpad virtuali, desktop remoto, altri software) non vengono toccati;
///  - Stop()/Dispose() rimuovono l'hook e il mouse torna immediatamente normale.
/// </summary>
public sealed class LowLevelMouseInterceptor : IDisposable
{
    private const double OutputIntervalSeconds = 0.004;   // 250 Hz
    private const double HeartbeatTimeoutSeconds = 0.25;
    private const double DiagnosticsIntervalSeconds = 0.05;

    private readonly TremorSuppressionFilter _filter;
    private readonly object _sync = new();

    private Thread? _hookThread;
    private Thread? _outputThread;
    private uint _hookThreadId;
    private volatile bool _running;
    private IntPtr _hook;
    private Interop.LowLevelMouseProc? _proc; // tenuto in un campo: il GC non deve raccoglierlo

    private long _lastOutputTick;
    private int _originX, _originY;
    private int _lastSetX, _lastSetY;
    private bool _needsResync = true;

    public LowLevelMouseInterceptor(TremorSuppressionFilter filter)
    {
        _filter = filter;
    }

    /// <summary>Diagnostica a ~20 Hz (sollevato sul thread di uscita).</summary>
    public event EventHandler<TremorFilterOutput>? Diagnostics;

    /// <summary>Errore di installazione dell'hook (sollevato sul thread dell'hook).</summary>
    public event EventHandler<string>? Failed;

    public bool IsRunning => _running;

    public void Start()
    {
        if (_running)
            return;

        _running = true;
        _needsResync = true;
        Volatile.Write(ref _lastOutputTick, Stopwatch.GetTimestamp());

        _outputThread = new Thread(OutputLoop)
        {
            IsBackground = true,
            Name = "MouseStabilizer.Output",
            Priority = ThreadPriority.Highest
        };
        _hookThread = new Thread(HookLoop)
        {
            IsBackground = true,
            Name = "MouseStabilizer.Hook",
            Priority = ThreadPriority.Highest
        };

        _outputThread.Start();
        _hookThread.Start();
    }

    public void Stop()
    {
        if (!_running)
            return;

        _running = false; // da qui l'hook lascia passare tutto, anche se il thread tarda a chiudersi

        // La coda messaggi del thread può non esistere ancora subito dopo Start(): riprova.
        for (int attempt = 0; attempt < 20 && _hookThread is { IsAlive: true }; attempt++)
        {
            if (_hookThreadId != 0 &&
                Interop.PostThreadMessage(_hookThreadId, Interop.WM_QUIT, IntPtr.Zero, IntPtr.Zero) &&
                _hookThread.Join(100))
                break;
            Thread.Sleep(10);
        }

        _hookThread?.Join(1000);
        _outputThread?.Join(1000);
        _hookThread = null;
        _outputThread = null;
        _hookThreadId = 0;
    }

    public void Dispose() => Stop();

    private static double Now() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    // ------------------------------------------------------------------ hook thread

    private void HookLoop()
    {
        Interop.SetThreadDpiAwarenessContext(Interop.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        _hookThreadId = Interop.GetCurrentThreadId();
        _proc = HookCallback;
        _hook = Interop.SetWindowsHookEx(Interop.WH_MOUSE_LL, _proc, Interop.GetModuleHandle(null), 0);

        if (_hook == IntPtr.Zero)
        {
            _running = false;
            Failed?.Invoke(this, $"SetWindowsHookEx fallito (errore {Marshal.GetLastWin32Error()}).");
            return;
        }

        try
        {
            while (_running && Interop.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                Interop.TranslateMessage(ref msg);
                Interop.DispatchMessage(ref msg);
            }
        }
        finally
        {
            Interop.UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || !_running)
            return Interop.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

        var data = Marshal.PtrToStructure<Interop.MSLLHOOKSTRUCT>(lParam);
        bool injected = (data.flags & (Interop.LLMHF_INJECTED | Interop.LLMHF_LOWER_IL_INJECTED)) != 0;
        if (injected)
            return Interop.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);

        int message = wParam.ToInt32();
        double now = Now();

        if (message == Interop.WM_MOUSEMOVE)
        {
            bool outputAlive = now - Volatile.Read(ref _lastOutputTick) / (double)Stopwatch.Frequency
                               < HeartbeatTimeoutSeconds;
            if (!_filter.Settings.Enabled || !outputAlive)
            {
                _needsResync = true;
                return Interop.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
            }

            // pt è dove Windows porterebbe il cursore (accelerazione inclusa).
            // Il cursore reale è fermo dove l'abbiamo messo noi: la differenza è il delta fisico.
            Interop.GetCursorPos(out var current);
            int dx = data.pt.X - current.X;
            int dy = data.pt.Y - current.Y;

            lock (_sync)
            {
                if (!_needsResync && (dx != 0 || dy != 0))
                    _filter.PushRawDelta(dx, dy, now);
            }
            return (IntPtr)1; // blocca il movimento fisico
        }

        if (IsButtonMessage(message))
        {
            lock (_sync)
                _filter.NotifyButton(now);
        }

        return Interop.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private static bool IsButtonMessage(int message) => message is
        Interop.WM_LBUTTONDOWN or Interop.WM_LBUTTONUP or
        Interop.WM_RBUTTONDOWN or Interop.WM_RBUTTONUP or
        Interop.WM_MBUTTONDOWN or Interop.WM_MBUTTONUP or
        Interop.WM_XBUTTONDOWN or Interop.WM_XBUTTONUP;

    /// <summary>Limita il cursore filtrato allo schermo virtuale (tutti i monitor).</summary>
    private (double X, double Y) ClampToVirtualScreen()
    {
        int left = Interop.GetSystemMetrics(Interop.SM_XVIRTUALSCREEN);
        int top = Interop.GetSystemMetrics(Interop.SM_YVIRTUALSCREEN);
        int width = Interop.GetSystemMetrics(Interop.SM_CXVIRTUALSCREEN);
        int height = Interop.GetSystemMetrics(Interop.SM_CYVIRTUALSCREEN);
        return _filter.ClampOutputPosition(left - _originX, top - _originY,
            left + width - 1 - _originX, top + height - 1 - _originY);
    }

    // ------------------------------------------------------------------ output thread

    private void OutputLoop()
    {
        Interop.SetThreadDpiAwarenessContext(Interop.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        Interop.timeBeginPeriod(1);
        double nextDiagnostics = 0;

        try
        {
            double next = Now();
            while (_running)
            {
                double now = Now();
                TremorFilterOutput output;

                lock (_sync)
                {
                    Interop.GetCursorPos(out var current);

                    // Il cursore è stato spostato da qualcun altro (o è la prima volta):
                    // riparti da lì senza "strattoni".
                    if (_needsResync || current.X != _lastSetX || current.Y != _lastSetY)
                    {
                        _originX = current.X;
                        _originY = current.Y;
                        _lastSetX = current.X;
                        _lastSetY = current.Y;
                        _filter.Reset();
                        _needsResync = false;
                    }

                    output = _filter.Update(now);

                    if (_filter.Settings.Enabled)
                    {
                        var (clampedX, clampedY) = ClampToVirtualScreen();
                        int targetX = _originX + (int)Math.Round(clampedX);
                        int targetY = _originY + (int)Math.Round(clampedY);
                        if (targetX != _lastSetX || targetY != _lastSetY)
                        {
                            Interop.SetCursorPos(targetX, targetY);
                            // rileggi: Windows può aver limitato la posizione ai bordi
                            Interop.GetCursorPos(out var applied);
                            _lastSetX = applied.X;
                            _lastSetY = applied.Y;
                        }
                    }
                    else
                    {
                        _needsResync = true;
                    }
                }

                Volatile.Write(ref _lastOutputTick, Stopwatch.GetTimestamp());

                if (now >= nextDiagnostics)
                {
                    nextDiagnostics = now + DiagnosticsIntervalSeconds;
                    Diagnostics?.Invoke(this, output);
                }

                next += OutputIntervalSeconds;
                double wait = next - Now();
                if (wait > 0.0015)
                    Thread.Sleep(1);
                else if (wait < -0.05)
                    next = Now(); // siamo rimasti indietro (es. PC sospeso): non recuperare a raffica
            }
        }
        finally
        {
            Interop.timeEndPeriod(1);
        }
    }

    // ------------------------------------------------------------------ P/Invoke

    private static class Interop
    {
        public const int WH_MOUSE_LL = 14;
        public const uint WM_QUIT = 0x0012;
        public const int WM_MOUSEMOVE = 0x0200;
        public const int WM_LBUTTONDOWN = 0x0201;
        public const int WM_LBUTTONUP = 0x0202;
        public const int WM_RBUTTONDOWN = 0x0204;
        public const int WM_RBUTTONUP = 0x0205;
        public const int WM_MBUTTONDOWN = 0x0207;
        public const int WM_MBUTTONUP = 0x0208;
        public const int WM_XBUTTONDOWN = 0x020B;
        public const int WM_XBUTTONUP = 0x020C;
        public const uint LLMHF_INJECTED = 0x00000001;
        public const uint LLMHF_LOWER_IL_INJECTED = 0x00000002;
        public const int SM_XVIRTUALSCREEN = 76;
        public const int SM_YVIRTUALSCREEN = 77;
        public const int SM_CXVIRTUALSCREEN = 78;
        public const int SM_CYVIRTUALSCREEN = 79;
        public static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public UIntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
            public uint lPrivate;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr GetModuleHandle(string? lpModuleName);

        [DllImport("kernel32.dll")]
        public static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        public static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool TranslateMessage(ref MSG lpMsg);

        [DllImport("user32.dll")]
        public static extern IntPtr DispatchMessage(ref MSG lpMsg);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetCursorPos(out POINT point);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("winmm.dll")]
        public static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        public static extern uint timeEndPeriod(uint uPeriod);
    }
}
