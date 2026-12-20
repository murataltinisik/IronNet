<!-- Generated from README.md by scripts/build-skill.py; edit the README, not this file. -->
# Files: storage, upload checks, images, PDF documents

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

## PDF documents

```csharp
var pdf = new PdfDocument { Title = "Sipariş özeti", Footer = new PageFooter(Left: "IronNet A.Ş.") }
    .Add(new Heading("Sipariş #1042"))
    .Add(new Columns((1, new KeyValues([("Müşteri", order.Customer), ("Tarih", order.Date.ToString("d"))])),
                     (1, new QrCode($"https://shop.example/o/{order.Id}") { Align = Align.Right })))
    .Add(new Table([new TableColumn("Ürün", 3), new TableColumn("Adet", 1, Align.Right), new TableColumn("Tutar", 1, Align.Right)])
        .Row("Kalem", "3", "90,00 TL"))
    .ToPdf();                                    // byte[]; WriteTo(stream) for large documents

byte[] invoicePdf = InvoicePdf.Create(invoice, new InvoicePdfOptions { Logo = logoPng,
    BankAccounts = [new BankAccount("Ziraat Bankası", "TR..")] });
```

`IronNet.Documents` lays blocks out on pages and draws them with SkiaSharp (MIT; no AGPL or paid PDF library):
`Paragraph`, `Heading` (kept with the block after it), `Table` (rows never split; a long table continues on the
next page with its header repeated; weights or fixed widths, zebra rows, borders), `Columns`, `Stack`, `Box`,
`KeyValues`, `Image`, `QrCode` (vector modules, sharp at any zoom), `Spacer`, `Rule` and `PageBreak`. A header
block and a footer (`{page}`, `{pages}`) are printed on every page. Text wraps at word boundaries and breaks
words longer than a line. The fonts are DejaVu Sans and DejaVu Sans Bold, with every Turkish letter and `₺`. Only the
glyphs the document uses are embedded, so a one-page invoice is about 70 KB and its text can be selected and
searched. For your corporate font use `PdfFonts.FromFiles(regular, bold)` (TrueType). Linux servers need no
system packages.

`InvoicePdf` prints an `IronNet.EInvoice` `Invoice` the way GİB's viewers do: seller and buyer, scenario, type,
number, date, ETTN, the lines (discount and withholding columns appear only when used), VAT per rate,
withholdings, the payable amount in words ("YALNIZ …"), notes, bank accounts and the GİB QR code (JSON with
`vkntckn`, `ettn`, `kdvmatrah(20)`, `odenecek`…). Use it as the copy for a buyer who is not an e-Fatura user, or as a
preview. The legal document is still the signed UBL that your integrator sends. `InvoicePdf.Document(...)` returns the
`PdfDocument` before rendering, so you can add blocks of your own.
