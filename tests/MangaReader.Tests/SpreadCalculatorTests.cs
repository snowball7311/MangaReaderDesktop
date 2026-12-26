using MangaReader.Core.Abstractions;
using MangaReader.Core.Enums;
using MangaReader.Core.Layout;
using Xunit;

namespace MangaReader.Tests;

public sealed class SpreadCalculatorTests
{
    private static PageSize Portrait => new(800, 1200);
    private static PageSize Landscape => new(1600, 1000);

    [Fact]
    public void DoublePage_Rtl_PlacesFirstPageAloneOnRight()
    {
        var pages = new[] { Portrait, Portrait, Portrait, Portrait, Portrait };

        var spreads = SpreadCalculator.BuildSpreads(pages, ReadingDirection.RightToLeft, PageLayoutMode.DoublePage);

        Assert.Equal(3, spreads.Count);
        // Página 1 individual a la derecha
        Assert.Null(spreads[0].LeftPageIndex);
        Assert.Equal(0, spreads[0].RightPageIndex);
        Assert.True(spreads[0].IsSinglePage);
        // En RTL, página 2 (índice 1) va a la derecha y página 3 (índice 2) a la izquierda
        Assert.Equal(2, spreads[1].LeftPageIndex);
        Assert.Equal(1, spreads[1].RightPageIndex);
        Assert.False(spreads[1].IsSinglePage);
        // Siguiente spread: página 4 a la derecha, página 5 a la izquierda
        Assert.Equal(4, spreads[2].LeftPageIndex);
        Assert.Equal(3, spreads[2].RightPageIndex);
    }

    [Fact]
    public void DoublePage_Ltr_PlacesFirstPageAloneOnLeft()
    {
        var pages = new[] { Portrait, Portrait, Portrait, Portrait, Portrait };

        var spreads = SpreadCalculator.BuildSpreads(pages, ReadingDirection.LeftToRight, PageLayoutMode.DoublePage);

        Assert.Equal(3, spreads.Count);
        // Página 1 individual a la izquierda
        Assert.Equal(0, spreads[0].LeftPageIndex);
        Assert.Null(spreads[0].RightPageIndex);
        Assert.True(spreads[0].IsSinglePage);
        // En LTR, página 2 (índice 1) va a la izquierda y página 3 (índice 2) a la derecha
        Assert.Equal(1, spreads[1].LeftPageIndex);
        Assert.Equal(2, spreads[1].RightPageIndex);
        Assert.Equal(3, spreads[2].LeftPageIndex);
        Assert.Equal(4, spreads[2].RightPageIndex);
    }

    [Fact]
    public void DoublePage_LandscapePage_IsDisplayedAsWideSingle()
    {
        var pages = new[] { Portrait, Landscape, Portrait, Portrait };

        var spreads = SpreadCalculator.BuildSpreads(pages, ReadingDirection.LeftToRight, PageLayoutMode.DoublePage);

        Assert.Equal(3, spreads.Count);
        Assert.True(spreads[1].IsWideSpread);
        Assert.True(spreads[1].IsSinglePage);
        Assert.Equal(1, spreads[1].LeftPageIndex);
        Assert.Null(spreads[1].RightPageIndex);
        // Las páginas siguientes vuelven a emparejarse normalmente
        Assert.Equal(2, spreads[2].LeftPageIndex);
        Assert.Equal(3, spreads[2].RightPageIndex);
    }
}
