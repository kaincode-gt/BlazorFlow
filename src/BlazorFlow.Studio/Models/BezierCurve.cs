using System.Globalization;
using System.Text.Json.Serialization;

namespace BlazorFlow.Studio.Models;

/// <summary>
/// Parametric cubic Bézier curve from (0, <see cref="StartY"/>) to (1, <see cref="EndY"/>)
/// controlled by handles (<see cref="X1"/>, <see cref="Y1"/>) and (<see cref="X2"/>, <see cref="Y2"/>).
/// Suitable for easing curves, color ramps, tonal curves, audio envelopes, and value remapping.
/// </summary>
public readonly record struct BezierCurve
{
    public double X1 { get; init; }
    public double Y1 { get; init; }
    public double X2 { get; init; }
    public double Y2 { get; init; }
    public double StartY { get; init; }
    public double EndY { get; init; }

    [JsonConstructor]
    public BezierCurve(
        double x1,
        double y1,
        double x2,
        double y2,
        double startY = 0.0,
        double endY = 1.0)
    {
        X1 = ClampFinite(x1, 0.0, 1.0, 0.25);
        Y1 = ClampFinite(y1, -0.5, 1.5, 0.25);
        X2 = ClampFinite(x2, 0.0, 1.0, 0.75);
        Y2 = ClampFinite(y2, -0.5, 1.5, 0.75);
        StartY = ClampFinite(startY, 0.0, 1.0, 0.0);
        EndY = ClampFinite(endY, 0.0, 1.0, 1.0);
    }

    public static BezierCurve Linear => new(0.25, 0.25, 0.75, 0.75, 0.0, 1.0);
    public static BezierCurve EaseIn => new(0.42, 0.0, 1.0, 1.0, 0.0, 1.0);
    public static BezierCurve EaseOut => new(0.0, 0.0, 0.58, 1.0, 0.0, 1.0);
    public static BezierCurve EaseInOut => new(0.42, 0.0, 0.58, 1.0, 0.0, 1.0);
    public static BezierCurve SCurve => new(0.65, 0.0, 0.35, 1.0, 0.0, 1.0);
    public static BezierCurve Invert => new(0.25, 0.75, 0.75, 0.25, 1.0, 0.0);

    public static IReadOnlyDictionary<string, BezierCurve> Presets { get; } =
        new Dictionary<string, BezierCurve>(StringComparer.OrdinalIgnoreCase)
        {
            ["Linear"] = Linear,
            ["EaseIn"] = EaseIn,
            ["EaseOut"] = EaseOut,
            ["EaseInOut"] = EaseInOut,
            ["S-Curve"] = SCurve,
            ["Invert"] = Invert
        };

    /// <summary>
    /// Evaluates the curve's Y value at horizontal position <paramref name="x"/> in [0, 1]
    /// using Newton-Raphson root-finding with bisection fallback.
    /// </summary>
    public double Evaluate(double x)
    {
        if (!double.IsFinite(x) || x <= 0.0) return StartY;
        if (x >= 1.0) return EndY;

        var t = SolveTForX(x);
        return SampleY(t);
    }

    /// <summary>
    /// Samples <paramref name="count"/> evenly spaced points along the curve.
    /// </summary>
    public IReadOnlyList<(double X, double Y)> Sample(int count = 32)
    {
        var n = Math.Max(2, count);
        var points = new (double X, double Y)[n];
        for (var i = 0; i < n; i++)
        {
            var x = i / (double)(n - 1);
            points[i] = (x, Evaluate(x));
        }
        return points;
    }

    /// <summary>
    /// Generates an SVG cubic Bézier path string mapped onto a canvas of size (<paramref name="width"/>, <paramref name="height"/>)
    /// with Y inverted so y=0 is at the bottom and y=1 is at the top.
    /// </summary>
    public string ToSvgPath(double width, double height, double pad = 0.0)
    {
        var innerW = Math.Max(1.0, width - pad * 2.0);
        var innerH = Math.Max(1.0, height - pad * 2.0);

        double MapX(double nx) => pad + nx * innerW;
        double MapY(double ny) => pad + (1.0 - ny) * innerH;

        return string.Create(
            CultureInfo.InvariantCulture,
            $"M {MapX(0.0):0.##} {MapY(StartY):0.##} C {MapX(X1):0.##} {MapY(Y1):0.##}, {MapX(X2):0.##} {MapY(Y2):0.##}, {MapX(1.0):0.##} {MapY(EndY):0.##}");
    }

    private double SampleX(double t)
    {
        var inv = 1.0 - t;
        return 3.0 * inv * inv * t * X1 + 3.0 * inv * t * t * X2 + t * t * t;
    }

    private double SampleDerivativeX(double t)
    {
        var inv = 1.0 - t;
        return 3.0 * inv * inv * X1 + 6.0 * inv * t * (X2 - X1) + 3.0 * t * t * (1.0 - X2);
    }

    private double SampleY(double t)
    {
        var inv = 1.0 - t;
        return inv * inv * inv * StartY
             + 3.0 * inv * inv * t * Y1
             + 3.0 * inv * t * t * Y2
             + t * t * t * EndY;
    }

    private double SolveTForX(double targetX)
    {
        var t = targetX;
        for (var i = 0; i < 8; i++)
        {
            var err = SampleX(t) - targetX;
            if (Math.Abs(err) < 1e-6)
            {
                return t;
            }

            var d = SampleDerivativeX(t);
            if (Math.Abs(d) < 1e-6)
            {
                break;
            }

            var next = t - err / d;
            if (next < 0.0 || next > 1.0)
            {
                break;
            }
            t = next;
        }

        // Guaranteed-convergence bisection fallback
        var lo = 0.0;
        var hi = 1.0;
        t = targetX;
        for (var i = 0; i < 24; i++)
        {
            var x = SampleX(t);
            if (Math.Abs(x - targetX) < 1e-6)
            {
                return t;
            }

            if (x < targetX) lo = t;
            else hi = t;
            t = (lo + hi) * 0.5;
        }

        return t;
    }

    private static double ClampFinite(double value, double min, double max, double fallback)
        => double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    public override string ToString()
        => string.Create(CultureInfo.InvariantCulture, $"cubic-bezier({X1:0.##}, {Y1:0.##}, {X2:0.##}, {Y2:0.##})");
}
