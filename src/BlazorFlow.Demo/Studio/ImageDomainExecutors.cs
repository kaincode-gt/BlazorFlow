using BlazorFlow.Core.Models;
using BlazorFlow.Execution;
using BlazorFlow.Studio.Models;

namespace BlazorFlow.Demo.Studio;

/// <summary>
/// Procedural RGBA8888 image executors for Layer 4 (Image Studio Demo).
/// Runs 100% locally in Blazor WASM or .NET backend with cooperative CancellationToken checks.
/// </summary>
public static class ImageDomainExecutors
{
    public static NodeExecutorRegistry RegisterImageDomainExecutors(this NodeExecutorRegistry registry)
    {
        registry.Register<GradientGeneratorData>(ImageDomainNodeTypes.Gradient, ExecuteGradientAsync);
        registry.Register<PatternGeneratorData>(ImageDomainNodeTypes.Pattern, ExecutePatternAsync);
        registry.Register<ToneCurveFilterData>(ImageDomainNodeTypes.ToneCurve, ExecuteToneCurveAsync);
        registry.Register<ColorAdjustFilterData>(ImageDomainNodeTypes.ColorAdjust, ExecuteColorAdjustAsync);
        registry.Register<BlendCompositeData>(ImageDomainNodeTypes.Blend, ExecuteBlendAsync);
        registry.Register<ImageViewerData>(ImageDomainNodeTypes.Viewer, ExecuteViewerAsync);
        return registry;
    }

    private static ValueTask<NodeExecutionResult> ExecuteGradientAsync(
        NodeModel<GradientGeneratorData> node,
        NodeExecutionContext ctx,
        CancellationToken ct)
    {
        var w = Math.Clamp(node.Data.Width, 32, 512);
        var h = Math.Clamp(node.Data.Height, 32, 512);
        var colorA = ctx.TryGetInputByLabel<FlowColor>("Color A", out var inA) ? inA : node.Data.FallbackColorA;
        var colorB = ctx.TryGetInputByLabel<FlowColor>("Color B", out var inB) ? inB : node.Data.FallbackColorB;
        var angleDeg = ctx.TryGetInputByLabel<double>("Angle", out var inAngle) ? inAngle : node.Data.Angle;
        var repeat = Math.Max(0.25, node.Data.Repeat);

        var rad = angleDeg * Math.PI / 180.0;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        var pixels = new byte[w * h * 4];

        for (var y = 0; y < h; y++)
        {
            if ((y & 31) == 0) ct.ThrowIfCancellationRequested();
            var ny = y / (double)(h - 1);
            var cy = ny - 0.5;

            for (var x = 0; x < w; x++)
            {
                var nx = x / (double)(w - 1);
                var cx = nx - 0.5;

                double t = node.Data.Style switch
                {
                    GradientStyle.Radial => Math.Min(1.0, Math.Sqrt(cx * cx + cy * cy) * 2.0),
                    GradientStyle.Conic => ((Math.Atan2(cy, cx) + rad) / (2.0 * Math.PI) % 1.0 + 1.0) % 1.0,
                    GradientStyle.Plasma => 0.5 + 0.25 * Math.Sin((nx * cos + ny * sin) * Math.PI * 3.0 * repeat)
                                               + 0.25 * Math.Cos((cx * cx + cy * cy) * 18.0 * repeat + rad),
                    _ => Math.Clamp(0.5 + (cx * cos + cy * sin), 0.0, 1.0)
                };

                if (node.Data.Style is GradientStyle.Linear or GradientStyle.Radial && repeat > 1.001)
                {
                    var scaled = t * repeat;
                    var frac = scaled - Math.Floor(scaled);
                    t = ((int)Math.Floor(scaled) & 1) == 1 ? 1.0 - frac : frac;
                }

                t = Math.Clamp(t, 0.0, 1.0);
                var idx = (y * w + x) * 4;
                pixels[idx] = LerpByte(colorA.R, colorB.R, t);
                pixels[idx + 1] = LerpByte(colorA.G, colorB.G, t);
                pixels[idx + 2] = LerpByte(colorA.B, colorB.B, t);
                pixels[idx + 3] = LerpByte((byte)(colorA.A * 255), (byte)(colorB.A * 255), t);
            }
        }

        var handle = new ImageBufferHandle(w, h, pixels, node.Data.Title);
        return ValueTask.FromResult(ctx.FirstOutput(handle, $"{w}×{h} {node.Data.Style}"));
    }

    private static ValueTask<NodeExecutionResult> ExecutePatternAsync(
        NodeModel<PatternGeneratorData> node,
        NodeExecutionContext ctx,
        CancellationToken ct)
    {
        var w = Math.Clamp(node.Data.Width, 32, 512);
        var h = Math.Clamp(node.Data.Height, 32, 512);
        var colorA = ctx.TryGetInputByLabel<FlowColor>("Color A", out var inA) ? inA : node.Data.FallbackColorA;
        var colorB = ctx.TryGetInputByLabel<FlowColor>("Color B", out var inB) ? inB : node.Data.FallbackColorB;
        var freq = ctx.TryGetInputByLabel<double>("Freq", out var inFreq) ? Math.Max(0.5, inFreq) : Math.Max(0.5, node.Data.Frequency);
        var phase = node.Data.Phase;
        var pixels = new byte[w * h * 4];

        for (var y = 0; y < h; y++)
        {
            if ((y & 31) == 0) ct.ThrowIfCancellationRequested();
            var ny = y / (double)(h - 1);
            var cy = ny - 0.5;

            for (var x = 0; x < w; x++)
            {
                var nx = x / (double)(w - 1);
                var cx = nx - 0.5;

                double t = node.Data.Pattern switch
                {
                    PatternStyle.Checker => (((int)Math.Floor(nx * freq) + (int)Math.Floor(ny * freq)) & 1) == 0 ? 0.0 : 1.0,
                    PatternStyle.Rings => 0.5 + 0.5 * Math.Sin(Math.Sqrt(cx * cx + cy * cy) * freq * Math.PI * 2.0 - phase),
                    PatternStyle.Dots => ComputeDots(nx, ny, freq),
                    _ => 0.5 + 0.5 * Math.Sin((nx * freq * Math.PI) + Math.Sin(ny * freq * Math.PI * 0.5 + phase) * 1.6)
                };

                t = Math.Clamp(t, 0.0, 1.0);
                var idx = (y * w + x) * 4;
                pixels[idx] = LerpByte(colorA.R, colorB.R, t);
                pixels[idx + 1] = LerpByte(colorA.G, colorB.G, t);
                pixels[idx + 2] = LerpByte(colorA.B, colorB.B, t);
                pixels[idx + 3] = LerpByte((byte)(colorA.A * 255), (byte)(colorB.A * 255), t);
            }
        }

        var handle = new ImageBufferHandle(w, h, pixels, node.Data.Title);
        return ValueTask.FromResult(ctx.FirstOutput(handle, $"{w}×{h} {node.Data.Pattern}"));
    }

    private static ValueTask<NodeExecutionResult> ExecuteToneCurveAsync(
        NodeModel<ToneCurveFilterData> node,
        NodeExecutionContext ctx,
        CancellationToken ct)
    {
        if (!ctx.TryGetInputByLabel<ImageBufferHandle>("Image", out var src) || src is null || src.IsDisposed)
        {
            return ValueTask.FromResult(NodeExecutionResult.Empty);
        }

        var curve = ctx.TryGetInputByLabel<BezierCurve>("Curve", out var inCurve) ? inCurve : node.Data.FallbackCurve;
        var strength = Math.Clamp(node.Data.Strength, 0.0, 1.0);

        // Precompute 256-entry LUT from the parametric Bezier curve
        var lut = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var mapped = Math.Clamp(curve.Evaluate(i / 255.0), 0.0, 1.0);
            var blended = (i / 255.0) * (1.0 - strength) + mapped * strength;
            lut[i] = (byte)Math.Round(Math.Clamp(blended, 0.0, 1.0) * 255.0);
        }

        var srcPixels = src.Pixels;
        var dst = new byte[srcPixels.Length];
        var ch = node.Data.Channel;

        for (var i = 0; i < srcPixels.Length; i += 4)
        {
            if ((i & 16383) == 0) ct.ThrowIfCancellationRequested();

            var r = srcPixels[i];
            var g = srcPixels[i + 1];
            var b = srcPixels[i + 2];
            var a = srcPixels[i + 3];

            switch (ch)
            {
                case ToneChannel.Red:
                    dst[i] = lut[r];
                    dst[i + 1] = g;
                    dst[i + 2] = b;
                    break;
                case ToneChannel.Green:
                    dst[i] = r;
                    dst[i + 1] = lut[g];
                    dst[i + 2] = b;
                    break;
                case ToneChannel.Blue:
                    dst[i] = r;
                    dst[i + 1] = g;
                    dst[i + 2] = lut[b];
                    break;
                case ToneChannel.Luminance:
                    var luma = (int)Math.Clamp(Math.Round(0.2126 * r + 0.7152 * g + 0.0722 * b), 0, 255);
                    var scale = luma > 0 ? lut[luma] / (double)luma : 1.0;
                    dst[i] = ClampByte(r * scale);
                    dst[i + 1] = ClampByte(g * scale);
                    dst[i + 2] = ClampByte(b * scale);
                    break;
                default:
                    dst[i] = lut[r];
                    dst[i + 1] = lut[g];
                    dst[i + 2] = lut[b];
                    break;
            }

            dst[i + 3] = a;
        }

        var handle = new ImageBufferHandle(src.Width, src.Height, dst, node.Data.Title);
        return ValueTask.FromResult(ctx.FirstOutput(handle, $"Curve {ch}"));
    }

    private static ValueTask<NodeExecutionResult> ExecuteColorAdjustAsync(
        NodeModel<ColorAdjustFilterData> node,
        NodeExecutionContext ctx,
        CancellationToken ct)
    {
        if (!ctx.TryGetInputByLabel<ImageBufferHandle>("Image", out var src) || src is null || src.IsDisposed)
        {
            return ValueTask.FromResult(NodeExecutionResult.Empty);
        }

        var brightness = node.Data.Brightness;
        var contrastFactor = Math.Max(0.0, 1.0 + node.Data.Contrast);
        var saturation = Math.Max(0.0, node.Data.Saturation);
        var vignette = ctx.TryGetInputByLabel<double>("Vignette", out var inVig)
            ? Math.Clamp(inVig, 0.0, 1.0)
            : Math.Clamp(node.Data.Vignette, 0.0, 1.0);
        var levels = node.Data.PosterizeLevels;

        var w = src.Width;
        var h = src.Height;
        var srcPixels = src.Pixels;
        var dst = new byte[srcPixels.Length];

        for (var y = 0; y < h; y++)
        {
            if ((y & 31) == 0) ct.ThrowIfCancellationRequested();
            var dy = (y / (double)(h - 1) - 0.5) * 2.0;

            for (var x = 0; x < w; x++)
            {
                var dx = (x / (double)(w - 1) - 0.5) * 2.0;
                var idx = (y * w + x) * 4;

                var r = srcPixels[idx] / 255.0;
                var g = srcPixels[idx + 1] / 255.0;
                var b = srcPixels[idx + 2] / 255.0;

                // Brightness + Contrast
                r = (r - 0.5) * contrastFactor + 0.5 + brightness;
                g = (g - 0.5) * contrastFactor + 0.5 + brightness;
                b = (b - 0.5) * contrastFactor + 0.5 + brightness;

                // Saturation
                var luma = 0.2126 * r + 0.7152 * g + 0.0722 * b;
                r = luma + (r - luma) * saturation;
                g = luma + (g - luma) * saturation;
                b = luma + (b - luma) * saturation;

                // Vignette
                if (vignette > 0.001)
                {
                    var distSq = dx * dx + dy * dy;
                    var atten = Math.Clamp(1.0 - distSq * vignette * 0.65, 0.0, 1.0);
                    r *= atten;
                    g *= atten;
                    b *= atten;
                }

                // Posterize
                if (levels >= 2)
                {
                    var step = levels - 1.0;
                    r = Math.Round(Math.Clamp(r, 0.0, 1.0) * step) / step;
                    g = Math.Round(Math.Clamp(g, 0.0, 1.0) * step) / step;
                    b = Math.Round(Math.Clamp(b, 0.0, 1.0) * step) / step;
                }

                dst[idx] = ClampByte(r * 255.0);
                dst[idx + 1] = ClampByte(g * 255.0);
                dst[idx + 2] = ClampByte(b * 255.0);
                dst[idx + 3] = srcPixels[idx + 3];
            }
        }

        var handle = new ImageBufferHandle(w, h, dst, node.Data.Title);
        return ValueTask.FromResult(ctx.FirstOutput(handle, $"{w}×{h}"));
    }

    private static ValueTask<NodeExecutionResult> ExecuteBlendAsync(
        NodeModel<BlendCompositeData> node,
        NodeExecutionContext ctx,
        CancellationToken ct)
    {
        var hasBase = ctx.TryGetInputByLabel<ImageBufferHandle>("Base", out var baseImg) && baseImg is { IsDisposed: false };
        var hasLayer = ctx.TryGetInputByLabel<ImageBufferHandle>("Layer", out var layerImg) && layerImg is { IsDisposed: false };

        if (!hasBase && !hasLayer) return ValueTask.FromResult(NodeExecutionResult.Empty);
        if (hasBase && !hasLayer) return ValueTask.FromResult(ctx.FirstOutput(baseImg!));
        if (!hasBase && hasLayer) return ValueTask.FromResult(ctx.FirstOutput(layerImg!));

        var opacity = ctx.TryGetInputByLabel<double>("Opacity", out var inOp)
            ? Math.Clamp(inOp, 0.0, 1.0)
            : Math.Clamp(node.Data.Opacity, 0.0, 1.0);

        var w = baseImg!.Width;
        var h = baseImg.Height;
        var lw = layerImg!.Width;
        var lh = layerImg.Height;
        var basePx = baseImg.Pixels;
        var layerPx = layerImg.Pixels;
        var dst = new byte[basePx.Length];
        var mode = node.Data.Mode;

        for (var y = 0; y < h; y++)
        {
            if ((y & 31) == 0) ct.ThrowIfCancellationRequested();
            var ly = Math.Min(lh - 1, (int)(y / (double)h * lh));

            for (var x = 0; x < w; x++)
            {
                var lx = Math.Min(lw - 1, (int)(x / (double)w * lw));
                var bIdx = (y * w + x) * 4;
                var lIdx = (ly * lw + lx) * 4;

                var br = basePx[bIdx] / 255.0;
                var bg = basePx[bIdx + 1] / 255.0;
                var bb = basePx[bIdx + 2] / 255.0;

                var lr = layerPx[lIdx] / 255.0;
                var lg = layerPx[lIdx + 1] / 255.0;
                var lb = layerPx[lIdx + 2] / 255.0;
                var effAlpha = opacity * (layerPx[lIdx + 3] / 255.0);

                var mr = BlendChannel(br, lr, mode);
                var mg = BlendChannel(bg, lg, mode);
                var mb = BlendChannel(bb, lb, mode);

                dst[bIdx] = ClampByte((br * (1.0 - effAlpha) + mr * effAlpha) * 255.0);
                dst[bIdx + 1] = ClampByte((bg * (1.0 - effAlpha) + mg * effAlpha) * 255.0);
                dst[bIdx + 2] = ClampByte((bb * (1.0 - effAlpha) + mb * effAlpha) * 255.0);
                dst[bIdx + 3] = Math.Max(basePx[bIdx + 3], (byte)Math.Round(effAlpha * 255.0));
            }
        }

        var handle = new ImageBufferHandle(w, h, dst, node.Data.Title);
        return ValueTask.FromResult(ctx.FirstOutput(handle, $"{mode} {Math.Round(opacity * 100)}%"));
    }

    private static ValueTask<NodeExecutionResult> ExecuteViewerAsync(
        NodeModel<ImageViewerData> node,
        NodeExecutionContext ctx,
        CancellationToken _)
    {
        if (!ctx.TryGetInputByLabel<ImageBufferHandle>("Image", out var img) || img is null || img.IsDisposed)
        {
            return ValueTask.FromResult(NodeExecutionResult.Empty);
        }

        // Passthrough the exact handle reference — ExecutionCache keeps it alive while either node holds it
        return ValueTask.FromResult(ctx.FirstOutput(img, $"{img.Width}×{img.Height}"));
    }

    private static double BlendChannel(double b, double l, BlendMode mode) => mode switch
    {
        BlendMode.Multiply => b * l,
        BlendMode.Screen => 1.0 - (1.0 - b) * (1.0 - l),
        BlendMode.Overlay => b < 0.5 ? 2.0 * b * l : 1.0 - 2.0 * (1.0 - b) * (1.0 - l),
        BlendMode.Difference => Math.Abs(b - l),
        BlendMode.Add => Math.Min(1.0, b + l),
        _ => l
    };

    private static double ComputeDots(double nx, double ny, double freq)
    {
        var fx = (nx * freq) % 1.0 - 0.5;
        var fy = (ny * freq) % 1.0 - 0.5;
        var d = Math.Sqrt(fx * fx + fy * fy);
        return Math.Clamp(1.0 - (d - 0.22) * 8.0, 0.0, 1.0);
    }

    private static byte LerpByte(byte a, byte b, double t)
        => ClampByte(a + (b - a) * t);

    private static byte ClampByte(double v)
        => (byte)Math.Clamp(Math.Round(v), 0, 255);
}
