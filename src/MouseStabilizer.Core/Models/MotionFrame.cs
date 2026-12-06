namespace MouseStabilizer.Core.Models;

public readonly record struct MotionFrame(double DeltaX, double DeltaY, long TimestampMilliseconds);

public readonly record struct FilterResult(
    double FilteredX,
    double FilteredY,
    double OriginalMagnitude,
    double FilteredMagnitude,
    double AppliedThreshold,
    FilterState State);

public enum FilterState
{
    Stationary,
    Filtering,
    Tracking,
    Calibrating
}
