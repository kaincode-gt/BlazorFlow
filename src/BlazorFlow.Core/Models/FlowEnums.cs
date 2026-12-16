namespace BlazorFlow.Core.Models;

public enum PortType
{
    Input,
    Output
}

public enum PortAlignment
{
    Left,
    Right,
    Top,
    Bottom
}

public enum EdgeType
{
    Bezier,
    SmoothStep,
    Straight
}

public enum BackgroundVariant
{
    Dots,
    Lines,
    Cross,
    None
}

public enum ControlsPosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public enum MinimapPosition
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public enum FlowTheme
{
    Dark,
    Light
}
