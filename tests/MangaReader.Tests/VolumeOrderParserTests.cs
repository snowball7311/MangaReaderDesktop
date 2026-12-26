using MangaReader.Core.Parsing;
using Xunit;

namespace MangaReader.Tests;

public sealed class VolumeOrderParserTests
{
    [Theory]
    [InlineData("Manga - Tomo 1.cbz", 1.0, "Tomo 1", "Manga", false)]
    [InlineData("Manga - Tomo 02.cbr", 2.0, "Tomo 2", "Manga", false)]
    [InlineData("Manga - Tomo 10.cbz", 10.0, "Tomo 10", "Manga", false)]
    [InlineData("Berserk - Volumen 03.pdf", 3.0, "Tomo 3", "Berserk", false)]
    [InlineData("Akira Volume 04.cbz", 4.0, "Tomo 4", "Akira", false)]
    [InlineData("One Piece Vol. 05.cbz", 5.0, "Tomo 5", "One Piece", false)]
    [InlineData("06 - Nombre del manga.cbz", 6.0, "Tomo 6", "Nombre del manga", false)]
    [InlineData("Manga 07.cbr", 7.0, "Tomo 7", "Manga", false)]
    [InlineData("Serie - Tomo 12.5.cbz", 12.5, "Tomo 12.5", "Serie", false)]
    [InlineData("Serie - Tomo 03 Extra.cbz", 3.0, "Especial 3", "Serie", false)]
    [InlineData("Archivo sin numero.cbz", null, "Archivo sin numero", "Archivo sin numero", true)]
    public void Parse_RecognizesConventionsAndFlagsAmbiguousNames(
        string fileName,
        double? expectedOrder,
        string expectedLabel,
        string expectedSeries,
        bool expectedNeedsReview)
    {
        var result = VolumeOrderParser.Parse(fileName);

        Assert.Equal(expectedOrder, result.DisplayOrder);
        Assert.Equal(expectedLabel, result.VolumeLabel);
        Assert.Equal(expectedSeries, result.SeriesTitleGuess);
        Assert.Equal(expectedNeedsReview, result.NeedsManualReview);
    }

    [Fact]
    public void NaturalSort_OrdersTomo2BeforeTomo10()
    {
        string[] files =
        [
            "Manga - Tomo 10.cbz",
            "Manga - Tomo 2.cbz",
            "Manga - Tomo 1.cbz",
            "Manga - Tomo 3.cbz"
        ];

        var sorted = files
            .Select(f => new { File = f, Order = VolumeOrderParser.Parse(f).DisplayOrder ?? double.MaxValue })
            .OrderBy(x => x.Order)
            .Select(x => x.File)
            .ToArray();

        Assert.Equal(
        [
            "Manga - Tomo 1.cbz",
            "Manga - Tomo 2.cbz",
            "Manga - Tomo 3.cbz",
            "Manga - Tomo 10.cbz"
        ], sorted);
    }
}
