using IronNet.Core.Exceptions;
using IronNet.Core.Interfaces;
using IronNet.Core.Options;
using IronNet.Core.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace IronNet.Imaging;

public enum ImageFormat { Jpeg, Png, Webp }

/// <summary>Fit: the whole image inside the box. Cover: fills the box exactly, the overflow is cropped from the center.</summary>
public enum ResizeMode { Fit, Cover }

/// <summary>A target size; images are never enlarged.</summary>
public sealed record ImageSize(int Width, int Height, ResizeMode Mode = ResizeMode.Fit)
{
    public string Suffix => $"{Width}x{Height}";
}

/// <param name="Format">Null keeps the input format (GIF and other formats become PNG).</param>
/// <param name="MaxSize">Shrinks larger images; null keeps the size.</param>
/// <param name="Quality">JPEG/WebP quality 1-100; null uses ImagingOptions.Quality.</param>
public sealed record ImageProcessing(ImageFormat? Format = null, ImageSize? MaxSize = null, int? Quality = null);

public sealed record ImageInfo(int Width, int Height, string Format, bool HasAlpha);

public sealed record ProcessedImage(byte[] Content, ImageFormat Format, int Width, int Height)
{
    public string ContentType => Format switch { ImageFormat.Png => "image/png", ImageFormat.Webp => "image/webp", _ => "image/jpeg" };
    public string Extension => Format switch { ImageFormat.Png => ".png", ImageFormat.Webp => ".webp", _ => ".jpg" };
}

/// <summary>Bound from "IronNet:Services:Imaging".</summary>
public class ImagingOptions : IValidatedOptions
{
    /// <summary>Width × height refused before decoding (a 1 KB PNG can claim 50,000 × 50,000).</summary>
    public long MaxPixels { get; set; } = 40_000_000;
    public int MaxInputBytes { get; set; } = 25 * 1024 * 1024;
    public int Quality { get; set; } = 82;

    public IEnumerable<string> Validate() => new OptionErrors()
        .Between(MaxPixels, 1, 500_000_000, "MaxPixels")
        .Between(MaxInputBytes, 1024, 512 * 1024 * 1024, "MaxInputBytes")
        .Between(Quality, 1, 100, "Quality");
}

/// <summary>The upload is not an image this server can read. 400.</summary>
public class InvalidImageException(string message) : SafeException(message);

public interface IImageProcessor
{
    /// <summary>Size and format from the header, without decoding the pixels.</summary>
    Task<ImageInfo> IdentifyAsync(Stream input, CancellationToken cancellationToken = default);

    /// <summary>
    /// Decodes, applies the camera orientation, optionally shrinks, and encodes
    /// again. The output never carries the input's metadata: EXIF, GPS position,
    /// camera serial numbers and embedded thumbnails are gone.
    /// </summary>
    Task<ProcessedImage> ProcessAsync(Stream input, ImageProcessing? processing = null, CancellationToken cancellationToken = default);

    /// <summary>One decode, one output per size (in the format of <paramref name="format"/> or the input's).</summary>
    Task<IReadOnlyList<ProcessedImage>> ThumbnailsAsync(Stream input, IReadOnlyList<ImageSize> sizes, ImageFormat? format = null, CancellationToken cancellationToken = default);
}

public sealed class SkiaImageProcessor(IOptions<ImagingOptions> options, ILocalizationService localization) : IImageProcessor
{
    public async Task<ImageInfo> IdentifyAsync(Stream input, CancellationToken cancellationToken = default)
    {
        using var data = await ReadAsync(input, cancellationToken);
        using var codec = Open(data);
        var (width, height) = Oriented(codec);
        return new ImageInfo(width, height, codec.EncodedFormat.ToString().ToLowerInvariant(), codec.Info.AlphaType != SKAlphaType.Opaque);
    }

    public async Task<ProcessedImage> ProcessAsync(Stream input, ImageProcessing? processing = null, CancellationToken cancellationToken = default)
    {
        processing ??= new ImageProcessing();
        using var data = await ReadAsync(input, cancellationToken);
        using var codec = Open(data);
        using var image = Decode(codec);
        var format = processing.Format ?? Natural(codec.EncodedFormat);
        return Encode(image, processing.MaxSize, format, processing.Quality);
    }

    public async Task<IReadOnlyList<ProcessedImage>> ThumbnailsAsync(Stream input, IReadOnlyList<ImageSize> sizes, ImageFormat? format = null, CancellationToken cancellationToken = default)
    {
        using var data = await ReadAsync(input, cancellationToken);
        using var codec = Open(data);
        using var image = Decode(codec);
        var target = format ?? Natural(codec.EncodedFormat);
        return sizes.Select(size => Encode(image, size, target, null)).ToList();
    }

    private async Task<SKData> ReadAsync(Stream input, CancellationToken cancellationToken)
    {
        var limit = options.Value.MaxInputBytes;
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit) throw new InvalidImageException(localization.Translate("Exceptions.Image.TooLarge"));
            buffer.Write(chunk, 0, read);
        }
        return SKData.CreateCopy(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }

    private SKCodec Open(SKData data)
    {
        var codec = SKCodec.Create(data);
        if (codec is null) throw new InvalidImageException(localization.Translate("Exceptions.Image.Invalid"));
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > options.Value.MaxPixels)
        {
            codec.Dispose();
            throw new InvalidImageException(localization.Translate("Exceptions.Image.TooLarge"));
        }
        return codec;
    }

    // Pixels upright as the camera meant them; the orientation tag itself is not written again.
    private SKBitmap Decode(SKCodec codec)
    {
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888,
            codec.Info.AlphaType == SKAlphaType.Opaque ? SKAlphaType.Opaque : SKAlphaType.Premul);
        var raw = new SKBitmap(info);
        var result = codec.GetPixels(info, raw.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            raw.Dispose();
            throw new InvalidImageException(localization.Translate("Exceptions.Image.Invalid"));
        }
        var origin = codec.EncodedOrigin;
        if (origin == SKEncodedOrigin.TopLeft) return raw;

        var (width, height) = Oriented(codec);
        var upright = new SKBitmap(new SKImageInfo(width, height, info.ColorType, info.AlphaType));
        using (var canvas = new SKCanvas(upright))
        {
            canvas.SetMatrix(OriginMatrix(origin, info.Width, info.Height));
            using var image = SKImage.FromBitmap(raw);
            // Quarter turns and mirrors land on whole pixels: no filtering needed.
            canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), null);
        }
        raw.Dispose();
        return upright;
    }

    private static (int Width, int Height) Oriented(SKCodec codec)
        => (int)codec.EncodedOrigin >= (int)SKEncodedOrigin.LeftTop
            ? (codec.Info.Height, codec.Info.Width)
            : (codec.Info.Width, codec.Info.Height);

    // Maps the stored pixels to the upright image for each EXIF orientation (1-8).
    private static SKMatrix OriginMatrix(SKEncodedOrigin origin, int w, int h) => origin switch
    {
        SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
        SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
        SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
        SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
        SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        _ => SKMatrix.Identity
    };

    private static ImageFormat Natural(SKEncodedImageFormat format) => format switch
    {
        SKEncodedImageFormat.Jpeg => ImageFormat.Jpeg,
        SKEncodedImageFormat.Webp => ImageFormat.Webp,
        _ => ImageFormat.Png
    };

    private ProcessedImage Encode(SKBitmap source, ImageSize? size, ImageFormat format, int? quality)
    {
        var (width, height, crop) = Target(source.Width, source.Height, size);
        SKBitmap output = source;
        if (width != source.Width || height != source.Height || crop != SKRectI.Create(0, 0, source.Width, source.Height))
        {
            output = new SKBitmap(new SKImageInfo(width, height, source.ColorType, source.AlphaType));
            using var canvas = new SKCanvas(output);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, crop, SKRect.Create(width, height), new SKSamplingOptions(SKCubicResampler.Mitchell), null);
        }
        try
        {
            // JPEG has no transparency: put it on white instead of black.
            if (format == ImageFormat.Jpeg && output.AlphaType != SKAlphaType.Opaque)
            {
                var flat = new SKBitmap(new SKImageInfo(output.Width, output.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
                using (var canvas = new SKCanvas(flat))
                {
                    canvas.Clear(SKColors.White);
                    using var image = SKImage.FromBitmap(output);
                    canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), null);
                }
                if (!ReferenceEquals(output, source)) output.Dispose();
                output = flat;
            }
            var skFormat = format switch { ImageFormat.Png => SKEncodedImageFormat.Png, ImageFormat.Webp => SKEncodedImageFormat.Webp, _ => SKEncodedImageFormat.Jpeg };
            using var encoded = output.Encode(skFormat, Math.Clamp(quality ?? options.Value.Quality, 1, 100))
                ?? throw new InvalidOperationException($"Encoding to {format} failed.");
            return new ProcessedImage(encoded.ToArray(), format, output.Width, output.Height);
        }
        finally
        {
            if (!ReferenceEquals(output, source)) output.Dispose();
        }
    }

    private static (int Width, int Height, SKRectI Crop) Target(int w, int h, ImageSize? size)
    {
        var all = SKRectI.Create(0, 0, w, h);
        if (size is null || size.Width <= 0 || size.Height <= 0) return (w, h, all);
        if (size.Mode == ResizeMode.Fit)
        {
            var scale = Math.Min(1, Math.Min((double)size.Width / w, (double)size.Height / h));
            return (Math.Max(1, (int)Math.Round(w * scale)), Math.Max(1, (int)Math.Round(h * scale)), all);
        }
        // Cover: the largest centered area with the box's aspect ratio, never enlarged.
        var ratio = (double)size.Width / size.Height;
        int cw = w, ch = (int)Math.Round(w / ratio);
        if (ch > h) { ch = h; cw = (int)Math.Round(h * ratio); }
        var crop = SKRectI.Create((w - cw) / 2, (h - ch) / 2, cw, ch);
        return (Math.Min(size.Width, cw), Math.Min(size.Height, ch), crop);
    }
}

public sealed record StoredImage(FileResult Original, IReadOnlyDictionary<string, FileResult> Thumbnails, int Width, int Height);

public static class ImagingExtensions
{
    public static IServiceCollection AddIronNetImaging(this IServiceCollection services, IConfiguration? configuration = null)
    {
        services.AddIronNetOptions<ImagingOptions>(configuration, "IronNet:Services:Imaging");
        services.AddSingleton<IImageProcessor, SkiaImageProcessor>();
        return services;
    }

    /// <summary>
    /// Stores an uploaded image without its metadata (optionally shrunk to
    /// <paramref name="maxSize"/>) and its thumbnails as "{name}-{w}x{h}". The
    /// storage service applies its usual upload checks to every file.
    /// </summary>
    public static async Task<StoredImage> SaveImageAsync(this IStorageService storage, IImageProcessor images, Stream upload, string name,
        IReadOnlyList<ImageSize> thumbnails, ImageSize? maxSize = null, ImageFormat? format = null, string? subFolder = null,
        CancellationToken cancellationToken = default)
    {
        using var copy = new MemoryStream();
        await upload.CopyToAsync(copy, cancellationToken);

        copy.Position = 0;
        var original = await images.ProcessAsync(copy, new ImageProcessing(format, maxSize), cancellationToken);
        using (var content = new MemoryStream(original.Content, writable: false))
        {
            var saved = await storage.SaveAsync(content, name + original.Extension, name, subFolder, cancellationToken);
            var thumbs = new Dictionary<string, FileResult>();
            if (thumbnails.Count > 0)
            {
                copy.Position = 0;
                var made = await images.ThumbnailsAsync(copy, thumbnails, original.Format, cancellationToken);
                for (var i = 0; i < made.Count; i++)
                {
                    using var thumb = new MemoryStream(made[i].Content, writable: false);
                    var thumbName = $"{name}-{thumbnails[i].Suffix}";
                    thumbs[thumbnails[i].Suffix] = await storage.SaveAsync(thumb, thumbName + made[i].Extension, thumbName, subFolder, cancellationToken);
                }
            }
            return new StoredImage(saved, thumbs, original.Width, original.Height);
        }
    }
}
