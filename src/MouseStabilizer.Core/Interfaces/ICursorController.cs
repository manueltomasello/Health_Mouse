namespace MouseStabilizer.Core.Interfaces;

public interface ICursorController
{
    void MoveRelative(double deltaX, double deltaY);
    void MoveStabilized(double originalX, double originalY, double filteredX, double filteredY);
    void Stop();
}
