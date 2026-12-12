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

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;
using MouseStabilizer.Core.Algorithms;
using MouseStabilizer.Core.Configuration;
using MouseStabilizer.Core.Interfaces;
using MouseStabilizer.Core.Models;
using MouseStabilizer.Windows.Cursor;
using MouseStabilizer.Windows.Hooks;
using MouseStabilizer.Windows.RawInput;

namespace MouseStabilizer.App.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly SettingsStore _store;
    private readonly MotionSettings _settings;
    private readonly TremorSuppressionFilter _engine;
    private readonly LowLevelMouseInterceptor _interceptor;
    private readonly List<(double T, double X, double Y)> _stationaryTrace = new();
    private double _traceX, _traceY;
    private double _rawSinceLastX, _rawSinceLastY;
    private double _lastOutputX, _lastOutputY;
    private double _tremorHz;
    private double _tremorAmplitude;
    private double _intentSpeed;
    private string _interceptStatus = "Non attivo";
    private StreamWriter? _recording;
    private DateTime _recordingStart;
    private string _recordingStatus = "";
    private readonly ICursorController _cursor;
    private readonly RawMouseInputSource _rawMouse;
    private EmergencyHotKey? _hotKey;
    private readonly DispatcherTimer _testTimer;
    private readonly DispatcherTimer _calibrationTimer;
    private int _testStep;
    private DateTime _calibrationStart;
    private readonly List<double> _stationarySamples = new();
    private readonly List<double> _slowSamples = new();
    private readonly List<double> _broadSamples = new();

    private double _originalMagnitude;
    private double _filteredMagnitude;
    private double _appliedThreshold;
    private string _filterState = "Fermo";
    private string _calibrationStatus = "Pronto";

    public MainViewModel()
    {
        _store = new SettingsStore();
        _settings = _store.Load();
        _engine = new TremorSuppressionFilter(_settings);
        _interceptor = new LowLevelMouseInterceptor(_engine);
        _interceptor.Diagnostics += OnFilterDiagnostics;
        _interceptor.Failed += (_, message) =>
            Application.Current?.Dispatcher.InvokeAsync(() => InterceptStatus = message);
        _cursor = new SendInputCursorController();
        _rawMouse = new RawMouseInputSource();
        _rawMouse.MotionReceived += OnMotionReceived;

        ToggleEnabledCommand = new RelayCommand(() => Enabled = !Enabled);
        ResetCommand = new RelayCommand(ResetSettings);
        TestMovementCommand = new RelayCommand(StartTestMovement);
        CalibrateCommand = new RelayCommand(StartCalibration);
        RecordCommand = new RelayCommand(ToggleRecording);

        _testTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _testTimer.Tick += TestTimerTick;
        _calibrationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _calibrationTimer.Tick += CalibrationTimerTick;
    }

    public RelayCommand ToggleEnabledCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand TestMovementCommand { get; }
    public RelayCommand CalibrateCommand { get; }
    public RelayCommand RecordCommand { get; }

    public string RecordingStatus
    {
        get => _recordingStatus;
        private set { _recordingStatus = value; OnPropertyChanged(); }
    }

    public string RecordButtonText => _recording is null ? "Registra movimenti" : "Ferma registrazione";

    /// <summary>
    /// Salva i movimenti grezzi del mouse (tempo, delta X, delta Y) in Documenti\MouseStabilizer.
    /// Servono per tarare il filtro sul tremore reale di un paziente.
    /// </summary>
    private void ToggleRecording()
    {
        if (_recording is null)
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MouseStabilizer");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"registrazione_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            _recording = new StreamWriter(file);
            _recording.WriteLine("t_ms,dx,dy");
            _recordingStart = DateTime.UtcNow;
            RecordingStatus = $"Registrazione in corso → {file}";
        }
        else
        {
            _recording.Dispose();
            _recording = null;
            RecordingStatus = $"Registrazione salvata ({(DateTime.UtcNow - _recordingStart).TotalSeconds:F0} s) in Documenti\\MouseStabilizer";
        }
        OnPropertyChanged(nameof(RecordButtonText));
    }

    public bool Enabled
    {
        get => _settings.Enabled;
        set { _settings.Enabled = value; SaveAndNotify(); OnPropertyChanged(); UpdateInterceptor(); }
    }

    public double Stabilization
    {
        get => _settings.StabilizationPercent;
        set { _settings.StabilizationPercent = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public double TremorSensitivity
    {
        get => _settings.TremorSensitivityPercent;
        set { _settings.TremorSensitivityPercent = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public double PointerSpeed
    {
        get => _settings.PointerSpeedPercent;
        set { _settings.PointerSpeedPercent = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public bool PrecisionMode
    {
        get => _settings.PrecisionMode;
        set { _settings.PrecisionMode = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public bool AdaptiveMode
    {
        get => _settings.AdaptiveMode;
        set { _settings.AdaptiveMode = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public double OriginalMagnitude
    {
        get => _originalMagnitude;
        private set { _originalMagnitude = value; OnPropertyChanged(); }
    }

    public double FilteredMagnitude
    {
        get => _filteredMagnitude;
        private set { _filteredMagnitude = value; OnPropertyChanged(); }
    }

    public double AppliedThreshold
    {
        get => _appliedThreshold;
        private set { _appliedThreshold = value; OnPropertyChanged(); }
    }

    public string FilterState
    {
        get => _filterState;
        private set { _filterState = value; OnPropertyChanged(); }
    }

    public string CalibrationStatus
    {
        get => _calibrationStatus;
        private set { _calibrationStatus = value; OnPropertyChanged(); }
    }

    public void AttachToWindow(IntPtr windowHandle)
    {
        _rawMouse.Start(windowHandle);
        _hotKey = new EmergencyHotKey(windowHandle);
        _hotKey.Activated += (_, _) =>
        {
            Enabled = false;
            _interceptor.Stop();
            _cursor.Stop();
            FilterState = "Disattivato";
            InterceptStatus = "Fermato con Ctrl+Alt+F9";
        };
        UpdateInterceptor();
    }

    /// <summary>Avvia/ferma l'intercettazione reale del mouse in base alle impostazioni.</summary>
    private void UpdateInterceptor()
    {
        if (_settings.Enabled && _settings.InterceptPhysicalMovement)
        {
            if (!_interceptor.IsRunning)
                _interceptor.Start();
            InterceptStatus = "Attivo: il tremore viene bloccato prima di Windows";
        }
        else
        {
            _interceptor.Stop();
            InterceptStatus = _settings.Enabled ? "Solo diagnostica" : "Non attivo";
        }
    }

    public string InterceptStatus
    {
        get => _interceptStatus;
        private set { _interceptStatus = value; OnPropertyChanged(); }
    }

    public double TremorHz
    {
        get => _tremorHz;
        private set { _tremorHz = value; OnPropertyChanged(); }
    }

    public double TremorAmplitude
    {
        get => _tremorAmplitude;
        private set { _tremorAmplitude = value; OnPropertyChanged(); }
    }

    public double IntentSpeed
    {
        get => _intentSpeed;
        private set { _intentSpeed = value; OnPropertyChanged(); }
    }

    public double ClickFreezeMilliseconds
    {
        get => _settings.ClickFreezeMilliseconds;
        set { _settings.ClickFreezeMilliseconds = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public bool DyskinesiaAssist
    {
        get => _settings.DyskinesiaAssist;
        set { _settings.DyskinesiaAssist = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public double DyskinesiaMinGain
    {
        get => _settings.DyskinesiaMinGainPercent;
        set { _settings.DyskinesiaMinGainPercent = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    private double _coherence = 1;
    public double Coherence
    {
        get => _coherence;
        private set { _coherence = value; OnPropertyChanged(); }
    }

    public bool SevereTremorMode
    {
        get => _settings.SevereTremorMode;
        set { _settings.SevereTremorMode = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public bool TremorCancellerEnabled
    {
        get => _settings.TremorCancellerEnabled;
        set { _settings.TremorCancellerEnabled = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public double SlowMotionGain
    {
        get => _settings.SlowMotionGainPercent;
        set { _settings.SlowMotionGainPercent = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    public double TremorFrequencyHz
    {
        get => _settings.TremorFrequencyHz;
        set { _settings.TremorFrequencyHz = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    // Diagnostica dal thread di uscita (~20 Hz) → thread UI
    private void OnFilterDiagnostics(object? sender, TremorFilterOutput output)
    {
        Application.Current?.Dispatcher.InvokeAsync(() =>
        {
            double outDx = output.X - _lastOutputX;
            double outDy = output.Y - _lastOutputY;
            _lastOutputX = output.X;
            _lastOutputY = output.Y;

            OriginalMagnitude = Math.Round(Math.Sqrt(_rawSinceLastX * _rawSinceLastX + _rawSinceLastY * _rawSinceLastY), 1);
            _rawSinceLastX = _rawSinceLastY = 0;
            // Un salto grande = risincronizzazione (cursore spostato da altri): non mostrarlo
            double moved = Math.Sqrt(outDx * outDx + outDy * outDy);
            FilteredMagnitude = moved > 500 ? 0 : Math.Round(moved, 1);
            AppliedThreshold = Math.Round(output.CutoffHz, 1);
            TremorHz = Math.Round(output.TremorHz, 1);
            TremorAmplitude = Math.Round(output.TremorAmplitude, 1);
            IntentSpeed = Math.Round(output.IntentSpeed, 0);
            Coherence = Math.Round(output.Coherence * 100, 0);
            FilterState = output.State switch
            {
                MouseStabilizer.Core.Models.FilterState.Stationary => "Fermo (tremore bloccato)",
                MouseStabilizer.Core.Models.FilterState.Filtering => "Filtraggio",
                MouseStabilizer.Core.Models.FilterState.Tracking => "Movimento volontario",
                _ => "Calibrazione"
            };
        });
    }

    public void ProcessWindowMessage(int message, IntPtr wParam)
    {
        _hotKey?.ProcessMessage(message, wParam);
    }

    public void StopUserModeCorrection()
    {
        Enabled = false;
        _interceptor.Stop();
        _cursor.Stop();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnMotionReceived(object? sender, MotionFrame frame)
    {
        // Raw Input riceve i delta fisici anche quando l'hook li blocca:
        // li usiamo solo per la diagnostica e la calibrazione.
        double magnitude = Math.Sqrt(frame.DeltaX * frame.DeltaX + frame.DeltaY * frame.DeltaY);
        _rawSinceLastX += frame.DeltaX;
        _rawSinceLastY += frame.DeltaY;
        _recording?.WriteLine(FormattableString.Invariant($"{frame.TimestampMilliseconds},{frame.DeltaX},{frame.DeltaY}"));

        if (!_interceptor.IsRunning)
        {
            OriginalMagnitude = Math.Round(magnitude, 1);
            FilteredMagnitude = Math.Round(magnitude, 1);
            FilterState = _settings.Enabled ? "Solo diagnostica" : "Disattivato";
        }

        if (_calibrationTimer.IsEnabled)
        {
            double elapsed = (DateTime.UtcNow - _calibrationStart).TotalSeconds;
            if (elapsed < 3)
            {
                _stationarySamples.Add(magnitude);
                _traceX += frame.DeltaX;
                _traceY += frame.DeltaY;
                _stationaryTrace.Add((frame.TimestampMilliseconds / 1000d, _traceX, _traceY));
            }
            else if (elapsed < 6) _slowSamples.Add(magnitude);
            else _broadSamples.Add(magnitude);
        }
    }

    private void StartTestMovement()
    {
        _testStep = 0;
        _testTimer.Start();
    }

    private void TestTimerTick(object? sender, EventArgs e)
    {
        _testStep++;
        if (_testStep > 180)
        {
            _testTimer.Stop();
            return;
        }

        double phase = _testStep * Math.PI / 24;
        _cursor.MoveRelative(Math.Cos(phase) * 1.5, Math.Sin(phase) * 0.5);
    }

    private void StartCalibration()
    {
        _stationarySamples.Clear();
        _slowSamples.Clear();
        _broadSamples.Clear();
        _stationaryTrace.Clear();
        _traceX = _traceY = 0;
        _calibrationStart = DateTime.UtcNow;
        CalibrationStatus = "1/3 Lasciare il mouse fermo";
        _calibrationTimer.Start();
    }

    private void CalibrationTimerTick(object? sender, EventArgs e)
    {
        double elapsed = (DateTime.UtcNow - _calibrationStart).TotalSeconds;
        if (elapsed < 3)
            CalibrationStatus = "1/3 Lasciare il mouse fermo";
        else if (elapsed < 6)
            CalibrationStatus = "2/3 Muovere lentamente";
        else if (elapsed < 9)
            CalibrationStatus = "3/3 Eseguire movimenti più ampi";
        else
        {
            _calibrationTimer.Stop();
            double stationaryNoise = Percentile(_stationarySamples, 95);
            double slow = Percentile(_slowSamples, 70);
            double broad = Percentile(_broadSamples, 70);
            _settings.DeadZonePixels = Math.Clamp(Math.Round(Math.Max(0.4, stationaryNoise * 1.15), 1), 0.4, 4);
            _settings.StabilizationPercent = Math.Clamp(Math.Round((8 - broad) * 8 + 35, 0), 20, 80);

            var tremor = TremorAnalyzer.Analyze(_stationaryTrace);
            if (tremor.Detected)
            {
                _settings.TremorFrequencyHz = Math.Round(tremor.FrequencyHz, 1);
                // Tremore ampio → filtro più forte
                _settings.StabilizationPercent = Math.Clamp(
                    Math.Max(_settings.StabilizationPercent, 40 + tremor.AmplitudePixels * 3), 20, 90);
                // Tremore ampio → filtro del 4° ordine
                _settings.SevereTremorMode = tremor.AmplitudePixels >= 15;
            }
            _engine.Reset();
            SaveAndNotify();
            CalibrationStatus = tremor.Detected
                ? $"Completata · tremore {tremor.FrequencyHz:F1} Hz, ±{tremor.AmplitudePixels:F1} px · soglia {_settings.DeadZonePixels:F1} px"
                : $"Completata · tremore non rilevato a riposo · soglia {_settings.DeadZonePixels:F1} px";
            OnPropertyChanged(nameof(DeadZonePixels));
            OnPropertyChanged(nameof(Stabilization));
            OnPropertyChanged(nameof(TremorFrequencyHz));
            OnPropertyChanged(nameof(SevereTremorMode));
        }
    }

    public double DeadZonePixels
    {
        get => _settings.DeadZonePixels;
        set { _settings.DeadZonePixels = value; SaveAndNotify(); OnPropertyChanged(); }
    }

    private static double Percentile(List<double> values, double percentile)
    {
        if (values.Count == 0)
            return 1;
        var ordered = values.Where(v => v > 0).OrderBy(v => v).ToList();
        if (ordered.Count == 0)
            return 1;
        int index = (int)Math.Clamp((percentile / 100d) * (ordered.Count - 1), 0, ordered.Count - 1);
        return ordered[index];
    }

    private void ResetSettings()
    {
        _store.Reset();
        var defaults = new MotionSettings();
        CopySettings(defaults);
        _engine.Reset();
        RefreshAllProperties();
    }

    private void CopySettings(MotionSettings source)
    {
        _settings.Enabled = source.Enabled;
        _settings.StabilizationPercent = source.StabilizationPercent;
        _settings.TremorSensitivityPercent = source.TremorSensitivityPercent;
        _settings.PointerSpeedPercent = source.PointerSpeedPercent;
        _settings.PrecisionMode = source.PrecisionMode;
        _settings.AdaptiveMode = source.AdaptiveMode;
        _settings.DeadZonePixels = source.DeadZonePixels;
        _settings.TremorFrequencyHz = source.TremorFrequencyHz;
        _settings.MaxCutoffHz = source.MaxCutoffHz;
        _settings.ClickFreezeMilliseconds = source.ClickFreezeMilliseconds;
        _settings.SlowMotionGainPercent = source.SlowMotionGainPercent;
        _settings.TremorCancellerEnabled = source.TremorCancellerEnabled;
        _settings.SevereTremorMode = source.SevereTremorMode;
        _settings.DyskinesiaAssist = source.DyskinesiaAssist;
        _settings.DyskinesiaMinGainPercent = source.DyskinesiaMinGainPercent;
        _settings.InterceptPhysicalMovement = source.InterceptPhysicalMovement;
    }

    private void RefreshAllProperties()
    {
        OnPropertyChanged(nameof(Enabled));
        OnPropertyChanged(nameof(Stabilization));
        OnPropertyChanged(nameof(TremorSensitivity));
        OnPropertyChanged(nameof(PointerSpeed));
        OnPropertyChanged(nameof(PrecisionMode));
        OnPropertyChanged(nameof(AdaptiveMode));
        OnPropertyChanged(nameof(DeadZonePixels));
        OnPropertyChanged(nameof(TremorFrequencyHz));
        OnPropertyChanged(nameof(ClickFreezeMilliseconds));
        OnPropertyChanged(nameof(SlowMotionGain));
        OnPropertyChanged(nameof(SevereTremorMode));
        OnPropertyChanged(nameof(TremorCancellerEnabled));
        OnPropertyChanged(nameof(DyskinesiaAssist));
        OnPropertyChanged(nameof(DyskinesiaMinGain));
        UpdateInterceptor();
    }

    private void SaveAndNotify()
    {
        _store.Save(_settings);
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        _testTimer.Stop();
        _calibrationTimer.Stop();
        _interceptor.Dispose();
        _recording?.Dispose();
        _rawMouse.Stop();
        _hotKey?.Dispose();
        GC.SuppressFinalize(this);
    }
}
