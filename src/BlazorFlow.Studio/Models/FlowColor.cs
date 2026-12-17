using System.Globalization;
using System.Text.Json.Serialization;

namespace BlazorFlow.Studio.Models;

/// <summary>
/// Domain-agnostic RGBA color value supporting HEX, RGB, HSL, and Alpha conversions.
/// </summary>
public readonly record struct FlowColor
{
    public byte R { get; init; }
    public byte G { get; init; }
    public byte B { get; init; }
    public double A { get; init; }

    [JsonConstructor]
    public FlowColor(byte r, byte g, byte b, double a = 1.0)
    {
        R = r;
        G = g;
        B = b;
        A = double.IsFinite(a) ? Math.Clamp(a, 0.0, 1.0) : 1.0;
    }

    public static FlowColor White => new(255, 255, 255, 1.0);
    public static FlowColor Black => new(0, 0, 0, 1.0);
    public static FlowColor AccentBlue => new(56, 189, 248, 1.0);

    public FlowColor WithAlpha(double alpha) => new(R, G, B, alpha);

    public string ToHex(bool includeAlpha = false)
    {
        if (!includeAlpha)
        {
            return $"#{R:X2}{G:X2}{B:X2}";
        }

        var alphaByte = (byte)Math.Round(Math.Clamp(A, 0.0, 1.0) * 255.0);
        return $"#{R:X2}{G:X2}{B:X2}{alphaByte:X2}";
    }

    public string ToCssRgba()
        => string.Create(CultureInfo.InvariantCulture, $"rgba({R}, {G}, {B}, {A:0.###})");

    /// <summary>
    /// Converts RGB to HSL where H is in [0, 360), S in [0, 1], and L in [0, 1].
    /// </summary>
    public (double H, double S, double L) ToHsl()
    {
        var r = R / 255.0;
        var g = G / 255.0;
        var b = B / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        var l = (max + min) * 0.5;

        if (delta < 1e-9)
        {
            return (0.0, 0.0, l);
        }

        var s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);

        double h;
        if (Math.Abs(max - r) < 1e-9)
        {
            h = ((g - b) / delta) + (g < b ? 6.0 : 0.0);
        }
        else if (Math.Abs(max - g) < 1e-9)
        {
            h = ((b - r) / delta) + 2.0;
        }
        else
        {
            h = ((r - g) / delta) + 4.0;
        }

        h *= 60.0;
        if (h >= 360.0) h -= 360.0;
        return (h, Math.Clamp(s, 0.0, 1.0), Math.Clamp(l, 0.0, 1.0));
    }

    /// <summary>
    /// Creates a <see cref="FlowColor"/> from HSL values (H in [0, 360), S in [0, 1], L in [0, 1]) and Alpha [0, 1].
    /// </summary>
    public static FlowColor FromHsl(double h, double s, double l, double a = 1.0)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        l = Math.Clamp(l, 0.0, 1.0);

        if (s < 1e-9)
        {
            var gray = (byte)Math.Round(l * 255.0);
            return new FlowColor(gray, gray, gray, a);
        }

        var q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        var p = 2.0 * l - q;
        var hk = h / 360.0;

        static double HueToRgb(double pVal, double qVal, double t)
        {
            if (t < 0.0) t += 1.0;
            if (t > 1.0) t -= 1.0;
            if (t < 1.0 / 6.0) return pVal + (qVal - pVal) * 6.0 * t;
            if (t < 0.5) return qVal;
            if (t < 2.0 / 3.0) return pVal + (qVal - pVal) * (2.0 / 3.0 - t) * 6.0;
            return pVal;
        }

        var r = (byte)Math.Round(HueToRgb(p, q, hk + 1.0 / 3.0) * 255.0);
        var g = (byte)Math.Round(HueToRgb(p, q, hk) * 255.0);
        var b = (byte)Math.Round(HueToRgb(p, q, hk - 1.0 / 3.0) * 255.0);
        return new FlowColor(r, g, b, a);
    }

    /// <summary>
    /// Parses #RGB, #RGBA, #RRGGBB, or #RRGGBBAA hex strings (with or without leading '#').
    /// </summary>
    public static bool TryParseHex(string? hex, out FlowColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        var span = hex.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#')
        {
            span = span[1..];
        }

        if (span.Length is 3 or 4)
        {
            if (!TryParseNibble(span[0], out var r) ||
                !TryParseNibble(span[1], out var g) ||
                !TryParseNibble(span[2], out var b))
            {
                return false;
            }

            var a = 1.0;
            if (span.Length == 4)
            {
                if (!TryParseNibble(span[3], out var ab)) return false;
                a = ab / 255.0;
            }

            color = new FlowColor(r, g, b, a);
            return true;
        }

        if (span.Length is 6 or 8)
        {
            if (!byte.TryParse(span[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) ||
                !byte.TryParse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) ||
                !byte.TryParse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                return false;
            }

            var a = 1.0;
            if (span.Length == 8)
            {
                if (!byte.TryParse(span[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var ab))
                {
                    return false;
                }
                a = ab / 255.0;
            }

            color = new FlowColor(r, g, b, a);
            return true;
        }

        return false;
    }

    public static FlowColor ParseHex(string hex)
        => TryParseHex(hex, out var c)
            ? c
            : throw new FormatException($"'{hex}' is not a valid HEX color.");

    private static bool TryParseNibble(char ch, out byte value)
    {
        if (byte.TryParse([ch], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n))
        {
            value = (byte)((n << 4) | n);
            return true;
        }

        value = 0;
        return false;
    }

    public override string ToString() => ToHex(includeAlpha: A < 0.999);
}
