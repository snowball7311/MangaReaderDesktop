using System.Globalization;
using System.Text.RegularExpressions;

namespace MangaReader.Core.Parsing;

public sealed record OrderParseResult(
    double? DisplayOrder,
    string VolumeLabel,
    string SeriesTitleGuess,
    double Confidence,
    bool IsSpecial,
    bool NeedsManualReview);

public static partial class VolumeOrderParser
{
    private static readonly Regex ExplicitKeywordRegex = MyExplicitKeywordRegex();
    private static readonly Regex LeadingNumberRegex = MyLeadingNumberRegex();
    private static readonly Regex SpecialKeywordRegex = MySpecialKeywordRegex();
    private static readonly Regex TrailingNumberRegex = MyTrailingNumberRegex();
    private static readonly Regex SeparatorTrimRegex = MySeparatorTrimRegex();

    public static OrderParseResult Parse(string fileNameOrPath)
    {
        var rawName = Path.GetFileNameWithoutExtension(fileNameOrPath)?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return new OrderParseResult(null, string.Empty, string.Empty, 0.0, false, true);
        }

        bool isSpecial = SpecialKeywordRegex.IsMatch(rawName);

        // 1. Convenciones explícitas: Tomo 01, Volumen 02, Volume 03, Vol. 04, Cap. 5, Capítulo 12.5
        var explicitMatch = ExplicitKeywordRegex.Match(rawName);
        if (explicitMatch.Success)
        {
            var numberStr = explicitMatch.Groups["num"].Value.Replace(',', '.');
            if (double.TryParse(numberStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var num))
            {
                var labelPrefix = isSpecial ? "Especial" : "Tomo";
                var formattedNum = FormatNumber(num);
                var seriesGuess = CleanSeriesTitle(rawName[..explicitMatch.Index]);
                if (string.IsNullOrWhiteSpace(seriesGuess))
                {
                    seriesGuess = CleanSeriesTitle(rawName[(explicitMatch.Index + explicitMatch.Length)..]);
                }

                double confidence = isSpecial ? 0.78 : 0.96;
                return new OrderParseResult(
                    num,
                    $"{labelPrefix} {formattedNum}",
                    seriesGuess,
                    confidence,
                    isSpecial,
                    NeedsManualReview: false);
            }
        }

        // 2. Número al inicio: "06 - Nombre del manga" o "06.5 Nombre"
        var leadingMatch = LeadingNumberRegex.Match(rawName);
        if (leadingMatch.Success)
        {
            var numberStr = leadingMatch.Groups["num"].Value.Replace(',', '.');
            if (double.TryParse(numberStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var num))
            {
                var seriesGuess = CleanSeriesTitle(rawName[leadingMatch.Length..]);
                var label = isSpecial ? $"Especial {FormatNumber(num)}" : $"Tomo {FormatNumber(num)}";
                return new OrderParseResult(
                    num,
                    label,
                    seriesGuess,
                    isSpecial ? 0.75 : 0.90,
                    isSpecial,
                    NeedsManualReview: false);
            }
        }

        // 3. Número al final: "Manga 05", "Berserk 12.5"
        var trailingMatch = TrailingNumberRegex.Match(rawName);
        if (trailingMatch.Success)
        {
            var numberStr = trailingMatch.Groups["num"].Value.Replace(',', '.');
            if (double.TryParse(numberStr, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var num))
            {
                var seriesGuess = CleanSeriesTitle(rawName[..trailingMatch.Index]);
                var label = isSpecial ? $"Especial {FormatNumber(num)}" : $"Tomo {FormatNumber(num)}";
                double confidence = isSpecial ? 0.65 : 0.85;
                return new OrderParseResult(
                    num,
                    label,
                    seriesGuess,
                    confidence,
                    isSpecial,
                    NeedsManualReview: confidence < 0.70);
            }
        }

        // 4. Sin número confiable: requiere intervención manual
        return new OrderParseResult(
            DisplayOrder: null,
            VolumeLabel: isSpecial ? "Especial" : rawName,
            SeriesTitleGuess: CleanSeriesTitle(rawName),
            Confidence: 0.20,
            IsSpecial: isSpecial,
            NeedsManualReview: true);
    }

    private static string CleanSeriesTitle(string input)
    {
        var cleaned = SeparatorTrimRegex.Replace(input, " ").Trim(' ', '-', '_', '.', '–', '—');
        return cleaned;
    }

    private static string FormatNumber(double value)
    {
        return value % 1 == 0
            ? ((int)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"(?i)(?:tomo|volumen|volume|vol\.?|cap[ií]tulo|cap\.?|ch\.?|t\.?|#)\s*(?<num>\d+(?:[.,]\d+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex MyExplicitKeywordRegex();

    [GeneratedRegex(@"^\s*(?<num>\d+(?:[.,]\d+)?)\s*(?:[-–—_.]|\s)+", RegexOptions.CultureInvariant)]
    private static partial Regex MyLeadingNumberRegex();

    [GeneratedRegex(@"(?i)\b(?:especial|special|extra|omake|bonus|one[- ]?shot|gaiden|side\s*story)\b", RegexOptions.CultureInvariant)]
    private static partial Regex MySpecialKeywordRegex();

    [GeneratedRegex(@"(?:^|[\s\-_–—])(?<num>\d+(?:[.,]\d+)?)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex MyTrailingNumberRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.CultureInvariant)]
    private static partial Regex MySeparatorTrimRegex();
}
