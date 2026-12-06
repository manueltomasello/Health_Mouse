using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Core.Interfaces;

public interface IRawMouseSource
{
    event EventHandler<MotionFrame>? MotionReceived;
    void Start(IntPtr windowHandle);
    void Stop();
}
