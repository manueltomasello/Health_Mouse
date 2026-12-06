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
    private readonly MotionFilterEngine _engine;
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
        _engine = new MotionFilterEngine(_settings);
        _cursor = new SendInputCursorController();
        _rawMouse = new RawMouseInputSource();
        _rawMouse.MotionReceived += OnMotionReceived;

        ToggleEnabledCommand = new RelayCommand(() => Enabled = !Enabled);
        ResetCommand = new RelayCommand(ResetSettings);
        TestMovementCommand = new RelayCommand(StartTestMovement);
        CalibrateCommand = new RelayCommand(StartCalibration);

        _testTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _testTimer.Tick += TestTimerTick;
        _calibrationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _calibrationTimer.Tick += CalibrationTimerTick;
    }

    public RelayCommand ToggleEnabledCommand { get; }
    public RelayCommand ResetCommand { get; }
    public RelayCommand TestMovementCommand { get; }
    public RelayCommand CalibrateCommand { get; }

    public bool Enabled
    {
        get => _settings.Enabled;
        set { _settings.Enabled = value; SaveAndNotify(); OnPropertyChanged(); }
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
            _cursor.Stop();
            FilterState = "Disattivato";
        };
    }

    public void ProcessWindowMessage(int message, IntPtr wParam)
    {
        _hotKey?.ProcessMessage(message, wParam);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnMotionReceived(object? sender, MotionFrame frame)
    {
        var result = _engine.Process(frame);
        OriginalMagnitude = Math.Round(result.OriginalMagnitude, 1);
        FilteredMagnitude = Math.Round(result.FilteredMagnitude, 1);
        AppliedThreshold = Math.Round(result.AppliedThreshold, 1);
        FilterState = result.State switch
        {
            MouseStabilizer.Core.Models.FilterState.Stationary => "Fermo",
            MouseStabilizer.Core.Models.FilterState.Filtering => "Filtraggio",
            MouseStabilizer.Core.Models.FilterState.Tracking => "Movimento",
            _ => "Calibrazione"
        };

        if (Enabled)
            _cursor.MoveStabilized(frame.DeltaX, frame.DeltaY, result.FilteredX, result.FilteredY);

        if (_calibrationTimer.IsEnabled)
        {
            double elapsed = (DateTime.UtcNow - _calibrationStart).TotalSeconds;
            if (elapsed < 3) _stationarySamples.Add(result.OriginalMagnitude);
            else if (elapsed < 6) _slowSamples.Add(result.OriginalMagnitude);
            else _broadSamples.Add(result.OriginalMagnitude);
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
        _engine.Reset();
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
            SaveAndNotify();
            CalibrationStatus = $"Completata · soglia suggerita {_settings.DeadZonePixels:F1} px";
            OnPropertyChanged(nameof(DeadZonePixels));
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
        _rawMouse.Stop();
        _hotKey?.Dispose();
        GC.SuppressFinalize(this);
    }
}
