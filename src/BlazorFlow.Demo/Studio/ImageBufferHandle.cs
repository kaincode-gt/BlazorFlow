namespace BlazorFlow.Demo.Studio;

/// <summary>
/// Lightweight handle wrapping an RGBA8888 pixel buffer in memory (zero JSON serialization).
/// Implements <see cref="IDisposable"/> so <see cref="BlazorFlow.Execution.ExecutionCache"/> releases
/// obsolete buffers deterministically when nodes are recomputed or deleted.
/// </summary>
public sealed class ImageBufferHandle : IDisposable
{
    private static long _totalCreated;
    private static long _totalDisposed;

    private byte[]? _pixels;
    private bool _disposed;

    public string HandleId { get; } = Guid.NewGuid().ToString("N")[..8];
    public int Width { get; }
    public int Height { get; }
    public string SourceTag { get; }
    public bool IsDisposed => _disposed;

    public static long TotalCreated => Interlocked.Read(ref _totalCreated);
    public static long TotalDisposed => Interlocked.Read(ref _totalDisposed);
    public static long LiveHandleCount => Math.Max(0, TotalCreated - TotalDisposed);

    public byte[] Pixels => _pixels ?? throw new ObjectDisposedException(nameof(ImageBufferHandle));
    public ReadOnlyMemory<byte> PixelMemory => Pixels;

    public ImageBufferHandle(int width, int height, byte[] rgbaPixels, string sourceTag)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        ArgumentNullException.ThrowIfNull(rgbaPixels);
        if (rgbaPixels.Length < width * height * 4)
        {
            throw new ArgumentException("Pixel buffer is smaller than width * height * 4.", nameof(rgbaPixels));
        }

        Width = width;
        Height = height;
        _pixels = rgbaPixels;
        SourceTag = sourceTag;
        Interlocked.Increment(ref _totalCreated);
    }

    /// <summary>
    /// Computes a 32-bin normalized luminance histogram [0.0..1.0] for the preview panel.
    /// </summary>
    public double[] ComputeLuminanceHistogram(int bins = 32)
    {
        var result = new double[bins];
        if (_disposed || _pixels is null) return result;

        var pixels = _pixels;
        var counts = new int[bins];
        var stride = Math.Max(1, (Width * Height) / 4096); // Subsample cleanly for instant UI updates
        var maxCount = 1;

        for (var p = 0; p < Width * Height; p += stride)
        {
            var idx = p * 4;
            var luma = (0.2126 * pixels[idx] + 0.7152 * pixels[idx + 1] + 0.0722 * pixels[idx + 2]) / 255.0;
            var bin = Math.Clamp((int)(luma * (bins - 1)), 0, bins - 1);
            var next = ++counts[bin];
            if (next > maxCount) maxCount = next;
        }

        for (var i = 0; i < bins; i++)
        {
            result[i] = counts[i] / (double)maxCount;
        }
        return result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pixels = null;
        Interlocked.Increment(ref _totalDisposed);
    }
}
