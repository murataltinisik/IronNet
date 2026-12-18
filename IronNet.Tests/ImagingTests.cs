using System.Buffers.Binary;
using IronNet.Core.Interfaces;
using IronNet.Core.Storage;
using IronNet.Imaging;
using IronNet.Testing;
using Microsoft.Extensions.Options;
using SkiaSharp;
using Xunit;

namespace IronNet.Tests;

public class ImagingTests
{
    private static SkiaImageProcessor Processor(int maxBytes = 25 * 1024 * 1024, long maxPixels = 40_000_000)
        => new(Options.Create(new ImagingOptions { MaxInputBytes = maxBytes, MaxPixels = maxPixels }), new TestLocalization());

    // 40 × 20: left half red, right half blue.
    private static byte[] Jpeg(int width = 40, int height = 20)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            using var red = new SKPaint { Color = SKColors.Red };
            using var blue = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(0, 0, width / 2f, height, red);
            canvas.DrawRect(width / 2f, 0, width / 2f, height, blue);
        }
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        return data.ToArray();
    }

    // EXIF with orientation 6 (rotate 90° clockwise) and a GPS latitude, as phones write it.
    private static byte[] WithExif(byte[] jpeg)
    {
        var tiff = new byte[56];
        "II"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(8), 2);
        Entry(tiff, 10, 0x0112, 3, 1, 6);
        Entry(tiff, 22, 0x8825, 4, 1, 38);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(38), 1);
        Entry(tiff, 40, 0x0001, 2, 2, 'N');
        var payload = "Exif\0\0"u8.ToArray().Concat(tiff).ToArray();
        var segment = new byte[4 + payload.Length];
        segment[0] = 0xFF; segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);
        return jpeg[..2].Concat(segment).Concat(jpeg[2..]).ToArray();

        static void Entry(byte[] b, int at, ushort tag, ushort type, uint count, uint value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), tag);
            BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at + 2), type);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 4), count);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at + 8), value);
        }
    }

    private static bool Contains(byte[] data, byte[] part) => data.AsSpan().IndexOf(part) >= 0;

    [Fact]
    public async Task Metadata_is_removed_and_the_camera_orientation_applied()
    {
        var photo = WithExif(Jpeg());
        Assert.True(Contains(photo, "Exif\0\0"u8.ToArray()));
        var processor = Processor();

        var info = await processor.IdentifyAsync(new MemoryStream(photo));
        Assert.Equal((20, 40, "jpeg"), (info.Width, info.Height, info.Format));

        var result = await processor.ProcessAsync(new MemoryStream(photo));
        Assert.Equal((ImageFormat.Jpeg, 20, 40, "image/jpeg"), (result.Format, result.Width, result.Height, result.ContentType));
        Assert.False(Contains(result.Content, "Exif"u8.ToArray()));

        using var upright = SKBitmap.Decode(result.Content);
        // The left (red) half of the stored image is on top once turned clockwise.
        Assert.True(upright.GetPixel(10, 5).Red > 200 && upright.GetPixel(10, 5).Blue < 60);
        Assert.True(upright.GetPixel(10, 35).Blue > 200 && upright.GetPixel(10, 35).Red < 60);
    }

    [Fact]
    public async Task Thumbnails_fit_or_cover_and_are_never_enlarged()
    {
        var thumbs = await Processor().ThumbnailsAsync(new MemoryStream(Jpeg(400, 200)),
            [new ImageSize(100, 100), new ImageSize(100, 100, ResizeMode.Cover), new ImageSize(1000, 1000), new ImageSize(50, 50, ResizeMode.Cover)],
            ImageFormat.Webp);
        Assert.Equal([(100, 50), (100, 100), (400, 200), (50, 50)], thumbs.Select(t => (t.Width, t.Height)));
        Assert.All(thumbs, t => Assert.Equal(ImageFormat.Webp, t.Format));
        using var decoded = SKBitmap.Decode(thumbs[1].Content);
        Assert.Equal((100, 100), (decoded.Width, decoded.Height));
    }

    [Fact]
    public async Task Transparent_png_to_jpeg_gets_a_white_background()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(10, 10, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var processor = Processor();
        Assert.Equal(ImageFormat.Png, (await processor.ProcessAsync(new MemoryStream(png.ToArray()))).Format);
        var jpeg = await processor.ProcessAsync(new MemoryStream(png.ToArray()), new ImageProcessing(ImageFormat.Jpeg));
        using var decoded = SKBitmap.Decode(jpeg.Content);
        Assert.True(decoded.GetPixel(5, 5).Red > 240);
    }

    [Fact]
    public async Task Bombs_and_garbage_are_refused_before_decoding()
    {
        var processor = Processor(maxPixels: 1_000_000);
        // A valid PNG header claiming 50,000 × 50,000 pixels.
        using (var tiny = new SKBitmap(1, 1))
        using (var data = tiny.Encode(SKEncodedImageFormat.Png, 100))
        {
            var png = data.ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(16), 50_000);
            BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(20), 50_000);
            BinaryPrimitives.WriteUInt32BigEndian(png.AsSpan(29), Crc32(png.AsSpan(12, 17)));
            var bomb = await Assert.ThrowsAsync<InvalidImageException>(() => processor.ProcessAsync(new MemoryStream(png)));
            Assert.Equal("Exceptions.Image.TooLarge", bomb.Message);
        }
        var garbage = await Assert.ThrowsAsync<InvalidImageException>(() => processor.ProcessAsync(new MemoryStream("not an image"u8.ToArray())));
        Assert.Equal("Exceptions.Image.Invalid", garbage.Message);
        await Assert.ThrowsAsync<InvalidImageException>(() => Processor(maxBytes: 1024).ProcessAsync(new MemoryStream(Jpeg(400, 400))));
        Assert.Contains(new ImagingOptions { Quality = 0 }.Validate(), e => e.StartsWith("Quality"));
    }

    private static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }

    private sealed class MemoryStorage : IStorageService
    {
        public readonly Dictionary<string, byte[]> Files = [];

        public async Task<FileResult> SaveAsync(Stream fileStream, string fileName, string newFileName, string? subFolder = null, CancellationToken cancellationToken = default)
        {
            using var copy = new MemoryStream();
            await fileStream.CopyToAsync(copy, cancellationToken);
            var location = $"{subFolder}/{newFileName}{Path.GetExtension(fileName)}";
            Files[location] = copy.ToArray();
            return new FileResult { FileLocation = location, FileName = fileName, NewFileName = newFileName, FileSize = copy.Length, FileExtension = Path.GetExtension(fileName) };
        }

        public Task<Stream?> GetAsync(string fileLocation, CancellationToken cancellationToken = default)
            => Task.FromResult<Stream?>(Files.TryGetValue(fileLocation, out var b) ? new MemoryStream(b) : null);

        public Task DeleteAsync(string fileLocation, CancellationToken cancellationToken = default) => Task.FromResult(Files.Remove(fileLocation));

        public Task<bool> ExistsAsync(string fileLocation, CancellationToken cancellationToken = default) => Task.FromResult(Files.ContainsKey(fileLocation));
    }

    [Fact]
    public async Task An_upload_is_stored_clean_with_its_thumbnails()
    {
        var storage = new MemoryStorage();
        var stored = await storage.SaveImageAsync(Processor(), new MemoryStream(WithExif(Jpeg(400, 200))), "avatar-1",
            [new ImageSize(64, 64, ResizeMode.Cover), new ImageSize(128, 128)], maxSize: new ImageSize(300, 300), subFolder: "avatars");

        Assert.Equal((150, 300), (stored.Width, stored.Height));
        Assert.Equal(["avatars/avatar-1.jpg", "avatars/avatar-1-64x64.jpg", "avatars/avatar-1-128x128.jpg"], storage.Files.Keys);
        Assert.Equal("avatars/avatar-1-64x64.jpg", stored.Thumbnails["64x64"].FileLocation);
        Assert.All(storage.Files.Values, f => Assert.False(Contains(f, "Exif"u8.ToArray())));
        using var small = SKBitmap.Decode(storage.Files["avatars/avatar-1-128x128.jpg"]);
        Assert.Equal((64, 128), (small.Width, small.Height));
    }
}
