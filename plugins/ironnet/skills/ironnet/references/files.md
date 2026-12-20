<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Files: storage, upload checks, images

## Cloud storage

```csharp
builder.Services.AddIronNetS3Storage(builder.Configuration);          // or AddIronNetAzureBlobStorage
var file = await _storage.SaveAsync(stream, "photo.png", id.ToString(), "avatars");
string? link = await _storage.GetUrlAsync(file.FileLocation, TimeSpan.FromMinutes(10), "photo.png");

// large files straight from the browser
var target = await _storage.CreateUploadAsync("video.mp4", id.ToString(), "videos", TimeSpan.FromMinutes(15));
// ...client PUTs the file to target.Url with target.Headers, then:
var checkedFile = await _storage.ConfirmUploadAsync(target.FileLocation, "video.mp4");
```

Upload rules stay in `IronNet:Services:Storage`; the bucket/account in `S3` or `AzureBlob`.

## Upload checks

Uploads are refused when their first bytes do not match the extension or look like an executable.
Add `builder.Services.AddIronNetClamAv(builder.Configuration)` to scan every upload with clamd.

## Images

```csharp
builder.Services.AddIronNetImaging(builder.Configuration);

// an avatar: metadata removed, at most 1024 px, with two thumbnails
var image = await _storage.SaveImageAsync(_images, file.OpenReadStream(), $"avatar-{userId}",
    [new ImageSize(64, 64, ResizeMode.Cover), new ImageSize(256, 256)],
    maxSize: new ImageSize(1024, 1024), format: ImageFormat.Webp, subFolder: "avatars");
// image.Original.FileLocation, image.Thumbnails["64x64"].FileLocation
```

`IImageProcessor` (SkiaSharp, MIT) decodes and encodes every image again, so nothing of the original metadata
survives: EXIF, the **GPS position** of a phone photo, camera serial numbers, embedded thumbnails. The camera's
orientation is applied to the pixels first, so portraits stay upright. `Fit` keeps the whole image inside the
box, `Cover` fills it and crops the center; images are never enlarged. Transparent images saved as JPEG get a
white background. The header is checked before decoding: more than `MaxPixels` (40 MP) or `MaxInputBytes`
(25 MB) is refused (`Exceptions.Image.TooLarge`), so a small file claiming 50,000 × 50,000 pixels cannot
exhaust memory; unreadable data is `Exceptions.Image.Invalid`.
