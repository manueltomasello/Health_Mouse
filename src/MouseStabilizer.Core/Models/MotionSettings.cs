namespace MouseStabilizer.Core.Models;

public sealed class MotionSettings
{
    public bool Enabled { get; set; } = true;
    public double StabilizationPercent { get; set; } = 55;
    public double TremorSensitivityPercent { get; set; } = 50;
    public double PointerSpeedPercent { get; set; } = 100;
    public bool PrecisionMode { get; set; }
    public bool AdaptiveMode { get; set; } = true;
    public double DeadZonePixels { get; set; } = 1.2;
    public double TemporalAlpha { get; set; } = 0.38;
    public double DirectionPersistenceSeconds { get; set; } = 0.12;
    public double HysteresisRatio { get; set; } = 0.35;
    public double MaximumLatencyMilliseconds { get; set; } = 12;
}
