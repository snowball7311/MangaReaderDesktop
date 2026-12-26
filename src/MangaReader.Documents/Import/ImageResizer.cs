using MangaReader.Core.Abstractions;
using SkiaSharp;

namespace MangaReader.Documents.Import;

public static class ImageResizer
{
    public static PageSize GetImageSize(ReadOnlySpan<byte> encodedBytes)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(encodedBytes.ToArray()));
        if (codec is not null)
        {
            return new PageSize(codec.Info.Width, codec.Info.Height);
        }

        using var bitmap = SKBitmap.Decode(encodedBytes);
        return bitmap is null ? new PageSize(0, 0) : new PageSize(bitmap.Width, bitmap.Height);
    }

    public static byte[] ResizeToWebp(byte[] sourceBytes, int maxWidth, int maxHeight, int quality = 85)
    {
        using var original = SKBitmap.Decode(sourceBytes);
        if (original is null)
        {
            return sourceBytes;
        }

        return ResizeBitmapToWebp(original, maxWidth, maxHeight, quality);
    }

    public static byte[] ResizeBitmapToWebp(SKBitmap original, int maxWidth, int maxHeight, int quality = 85)
    {
        var (targetW, targetH) = FitWithin(original.Width, original.Height, maxWidth, maxHeight);
        if (targetW == original.Width && targetH == original.Height)
        {
            using var image = SKImage.FromBitmap(original);
            using var data = image.Encode(SKEncodedImageFormat.Webp, quality);
            return data.ToArray();
        }

        var info = new SKImageInfo(targetW, targetH, original.ColorType, original.AlphaType);
        using var resized = original.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var outputBitmap = resized ?? original;
        using var outputImage = SKImage.FromBitmap(outputBitmap);
        using var encoded = outputImage.Encode(SKEncodedImageFormat.Webp, quality);
        return encoded.ToArray();
    }

    public static (int Width, int Height) FitWithin(int width, int height, int maxWidth, int maxHeight)
    {
        if (width <= 0 || height <= 0 || maxWidth <= 0 || maxHeight <= 0)
        {
            return (Math.Max(1, width), Math.Max(1, height));
        }

        double scale = Math.Min(1.0, Math.Min((double)maxWidth / width, (double)maxHeight / height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}
