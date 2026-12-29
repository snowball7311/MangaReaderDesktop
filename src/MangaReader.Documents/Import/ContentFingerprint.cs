using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MangaReader.Core.Enums;
using MangaReader.Documents.Common;
using SharpCompress.Archives;
using SkiaSharp;

namespace MangaReader.Documents.Import;

public sealed record ContentFingerprintResult(
    string ContentHash,
    int PageCount,
    IReadOnlyList<string> PageHashes,
    IReadOnlyList<string> PerceptualHashes)
{
    public string PageHashesJson => JsonSerializer.Serialize(PageHashes);
    public string PerceptualHashesJson => JsonSerializer.Serialize(PerceptualHashes);
}

/// <summary>
/// Sistema determinista de huellas de contenido compartido con MangaReader iOS:
/// - Nivel 2: SHA-256 individual por página en orden natural → content_hash = SHA256(h1|h2|...|hn)
/// - Nivel 3: dHash perceptual (64 bits, 9x8 escala de grises) en hasta 24 páginas muestreadas equiespaciadas.
/// </summary>
public static class ContentFingerprint
{
    public const int MaxPerceptualSamples = 24;
    public const int MaxHammingDistancePerPage = 10;
    public const double MinMatchRatioForPossibleMatch = 0.85;

    private static readonly HashSet<string> SupportedImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp", ".bmp", ".gif", ".heic"
    };

    public static ContentFingerprintResult ComputeForArchive(string filePath)
    {
        using var archive = ArchiveFactory.OpenArchive(filePath);
        var entries = archive.Entries
            .Where(IsValidImageEntry)
            .OrderBy(e => e.Key ?? string.Empty, NaturalStringComparer.Instance)
            .ToList();

        if (entries.Count == 0)
        {
            return new ContentFingerprintResult(string.Empty, 0, [], []);
        }

        var sampleIndices = SelectSampleIndices(entries.Count, MaxPerceptualSamples);
        var pageHashes = new List<string>(entries.Count);
        var perceptualHashes = new List<string>(sampleIndices.Count);

        for (int i = 0; i < entries.Count; i++)
        {
            using var entryStream = entries[i].OpenEntryStream();
            using var ms = new MemoryStream();
            entryStream.CopyTo(ms);
            byte[] bytes = ms.ToArray();

            pageHashes.Add(ComputeSha256Hex(bytes));

            if (sampleIndices.Contains(i))
            {
                string? dhash = ComputeDHash64Hex(bytes);
                if (!string.IsNullOrEmpty(dhash))
                {
                    perceptualHashes.Add(dhash);
                }
            }
        }

        string joined = string.Join('|', pageHashes);
        string contentHash = ComputeSha256Hex(Encoding.UTF8.GetBytes(joined));
        return new ContentFingerprintResult(contentHash, entries.Count, pageHashes, perceptualHashes);
    }

    public static string? ComputeDHash64Hex(byte[] encodedImageBytes)
    {
        try
        {
            using var original = SKBitmap.Decode(encodedImageBytes);
            if (original is null) return null;

            var info = new SKImageInfo(9, 8, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using var resized = original.Resize(info, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
            if (resized is null) return null;

            ulong hash = 0;
            int bit = 0;
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    double left = Luminance(resized.GetPixel(x, y));
                    double right = Luminance(resized.GetPixel(x + 1, y));
                    if (left > right)
                    {
                        hash |= 1UL << bit;
                    }
                    bit++;
                }
            }

            return hash.ToString("x16");
        }
        catch
        {
            return null;
        }
    }

    public static double ComputeSimilarityRatio(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count == 0 || b.Count == 0 || a.Count != b.Count)
            return 0.0;

        int matched = 0;
        int compared = 0;
        for (int i = 0; i < a.Count; i++)
        {
            if (!TryParseHex64(a[i], out ulong ha) || !TryParseHex64(b[i], out ulong hb) || ha == 0 || hb == 0)
                continue;

            compared++;
            int dist = System.Numerics.BitOperations.PopCount(ha ^ hb);
            if (dist <= MaxHammingDistancePerPage)
            {
                matched++;
            }
        }

        return compared == 0 ? 0.0 : (double)matched / compared;
    }

    public static List<string> ParseHashList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static HashSet<int> SelectSampleIndices(int count, int maxSamples)
    {
        var result = new HashSet<int>();
        if (count <= 0 || maxSamples <= 0) return result;
        if (count <= maxSamples)
        {
            for (int i = 0; i < count; i++) result.Add(i);
            return result;
        }

        for (int i = 0; i < maxSamples; i++)
        {
            int idx = (int)Math.Round((double)i * (count - 1) / (maxSamples - 1));
            result.Add(Math.Clamp(idx, 0, count - 1));
        }
        return result;
    }

    private static double Luminance(SKColor c) => 0.299 * c.Red + 0.587 * c.Green + 0.114 * c.Blue;

    private static string ComputeSha256Hex(byte[] data)
    {
        byte[] digest = SHA256.HashData(data);
        return Convert.ToHexStringLower(digest);
    }

    private static bool TryParseHex64(string hex, out ulong value) =>
        ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out value);

    private static bool IsValidImageEntry(IArchiveEntry entry)
    {
        if (entry.IsDirectory || string.IsNullOrWhiteSpace(entry.Key))
            return false;

        if (entry.Key.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase))
            return false;

        string fileName = Path.GetFileName(entry.Key);
        if (fileName.StartsWith("._", StringComparison.Ordinal) ||
            string.Equals(fileName, "Thumbs.db", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(fileName, ".ds_store", StringComparison.OrdinalIgnoreCase))
            return false;

        return SupportedImageExtensions.Contains(Path.GetExtension(fileName));
    }
}
