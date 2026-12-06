using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Core.Interfaces;

public interface IMotionFilter
{
    MotionSettings Settings { get; }
    FilterResult Process(MotionFrame frame);
    void Reset();
}
