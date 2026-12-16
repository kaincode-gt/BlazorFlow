namespace BlazorFlow.Core.Models;

public sealed record ViewportState(double X, double Y, double Zoom)
{
    public static ViewportState Default { get; } = new(0, 0, 1.0);
}
