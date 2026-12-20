<!-- Generated from the source by scripts/build-skill.py; edit the XML comments, not this file. -->
# IronNet.Imaging

## Registration

- `IServiceCollection AddIronNetImaging(this IServiceCollection services, IConfiguration? configuration = null)`

## `IImageProcessor`

- `Task<ImageInfo> IdentifyAsync(Stream input, CancellationToken cancellationToken = default)`: Size and format from the header, without decoding the pixels.
- `Task<ProcessedImage> ProcessAsync(Stream input, ImageProcessing? processing = null, CancellationToken cancellationToken = default)`: Decodes, applies the camera orientation, optionally shrinks, and encodes again. The output never carries the input's metadata: EXIF, GPS position, camera serial numbers and embedded thumbnails are gone.
- `Task<IReadOnlyList<ProcessedImage>> ThumbnailsAsync(Stream input, IReadOnlyList<ImageSize> sizes, ImageFormat? format = null, CancellationToken cancellationToken = default)`: One decode, one output per size (in the format of `format` or the input's).
