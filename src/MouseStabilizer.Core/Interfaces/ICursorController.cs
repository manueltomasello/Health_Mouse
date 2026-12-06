namespace MouseStabilizer.Core.Interfaces;

public interface ICursorController
{
    void MoveRelative(double deltaX, double deltaY);
    void Stop();
}
