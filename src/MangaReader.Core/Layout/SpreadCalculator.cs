using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;

namespace MangaReader.Core.Layout;

public sealed record PageSpread(
    int? LeftPageIndex,
    int? RightPageIndex,
    bool IsSinglePage,
    bool IsWideSpread)
{
    public IEnumerable<int> GetPageIndices()
    {
        if (LeftPageIndex.HasValue) yield return LeftPageIndex.Value;
        if (RightPageIndex.HasValue) yield return RightPageIndex.Value;
    }

    public int PrimaryPageIndex => RightPageIndex ?? LeftPageIndex ?? 0;

    public int MaxPageIndex
    {
        get
        {
            if (LeftPageIndex.HasValue && RightPageIndex.HasValue)
            {
                return Math.Max(LeftPageIndex.Value, RightPageIndex.Value);
            }

            return LeftPageIndex ?? RightPageIndex ?? 0;
        }
    }
}

public static class SpreadCalculator
{
    /// <summary>
    /// Construye la secuencia de vistas (spreads) respetando:
    /// - Página individual cuando se selecciona SinglePage.
    /// - En DoublePage: primera página (índice 0) SIEMPRE sola:
    ///   * RTL (manga): individual a la derecha.
    ///   * LTR (cómic): individual a la izquierda.
    /// - Páginas apaisadas (ancho > alto) siempre ocupan una vista completa individual.
    /// </summary>
    public static IReadOnlyList<PageSpread> BuildSpreads(
        IReadOnlyList<PageSize> pageSizes,
        ReadingDirection direction,
        PageLayoutMode layoutMode)
    {
        var spreads = new List<PageSpread>();
        if (pageSizes.Count == 0)
        {
            return spreads;
        }

        if (layoutMode == PageLayoutMode.SinglePage)
        {
            for (int i = 0; i < pageSizes.Count; i++)
            {
                bool isWide = pageSizes[i].IsLandscape;
                spreads.Add(direction == ReadingDirection.RightToLeft
                    ? new PageSpread(null, i, true, isWide)
                    : new PageSpread(i, null, true, isWide));
            }

            return spreads;
        }

        // Doble página: página 1 (índice 0) siempre individual según dirección confirmada.
        bool firstIsWide = pageSizes[0].IsLandscape;
        spreads.Add(direction == ReadingDirection.RightToLeft
            ? new PageSpread(null, 0, true, firstIsWide)
            : new PageSpread(0, null, true, firstIsWide));

        int index = 1;
        while (index < pageSizes.Count)
        {
            if (pageSizes[index].IsLandscape)
            {
                spreads.Add(new PageSpread(index, null, true, true));
                index++;
                continue;
            }

            if (index + 1 < pageSizes.Count && !pageSizes[index + 1].IsLandscape)
            {
                if (direction == ReadingDirection.RightToLeft)
                {
                    // En RTL el lector lee primero la derecha (index) y luego la izquierda (index + 1).
                    spreads.Add(new PageSpread(index + 1, index, false, false));
                }
                else
                {
                    // En LTR el lector lee primero la izquierda (index) y luego la derecha (index + 1).
                    spreads.Add(new PageSpread(index, index + 1, false, false));
                }

                index += 2;
            }
            else
            {
                spreads.Add(direction == ReadingDirection.RightToLeft
                    ? new PageSpread(null, index, true, false)
                    : new PageSpread(index, null, true, false));
                index++;
            }
        }

        return spreads;
    }

    public static int FindSpreadIndexForPage(IReadOnlyList<PageSpread> spreads, int pageIndex)
    {
        for (int i = 0; i < spreads.Count; i++)
        {
            if (spreads[i].LeftPageIndex == pageIndex || spreads[i].RightPageIndex == pageIndex)
            {
                return i;
            }
        }

        return 0;
    }
}
