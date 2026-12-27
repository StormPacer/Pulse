namespace Pulse.Kit;

internal struct KitEdges
{
    public float Top, Right, Bottom, Left;
    public float Horizontal => Left + Right;
    public float Vertical => Top + Bottom;
}
