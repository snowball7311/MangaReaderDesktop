using System.Text.RegularExpressions;

namespace MangaReader.Documents.Common;

public sealed partial class NaturalStringComparer : IComparer<string>
{
    public static NaturalStringComparer Instance { get; } = new();

    private static readonly Regex TokenRegex = MyTokenRegex();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var xMatches = TokenRegex.Matches(x);
        var yMatches = TokenRegex.Matches(y);
        int count = Math.Min(xMatches.Count, yMatches.Count);

        for (int i = 0; i < count; i++)
        {
            string a = xMatches[i].Value;
            string b = yMatches[i].Value;

            bool aNum = long.TryParse(a, out long aVal);
            bool bNum = long.TryParse(b, out long bVal);

            int cmp = (aNum && bNum)
                ? aVal.CompareTo(bVal)
                : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

            if (cmp != 0) return cmp;
        }

        return xMatches.Count.CompareTo(yMatches.Count);
    }

    [GeneratedRegex(@"\d+|\D+", RegexOptions.CultureInvariant)]
    private static partial Regex MyTokenRegex();
}
