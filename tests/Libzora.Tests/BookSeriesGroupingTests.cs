using Libzora.Core;

namespace Libzora.Tests;

public sealed class BookSeriesGroupingTests
{
    private static BookSeriesCandidate Book(
        string id,
        string title,
        string authors = "作者",
        string? series = null,
        double? seriesIndex = null,
        params string[] fileTitles) =>
        new(id, title, authors, series, seriesIndex,
            fileTitles.Length == 0 ? null : fileTitles);

    [Fact]
    public void GroupsExplicitSeriesAndKeepsPositionOrder()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("b3", "第三部", series: "银河", seriesIndex: 3),
            Book("b1", "第一部", series: "银河", seriesIndex: 1),
            Book("other", "无关书籍"),
            Book("b2", "第二部", series: "银河", seriesIndex: 2)
        ]);

        var stack = Assert.Single(stacks);
        Assert.Equal("银河", stack.Title);
        Assert.Equal(["b1", "b2", "b3"], stack.Members.Select(member => member.Id));
    }

    [Fact]
    public void InfersSeriesFromTitleVolumeMarkers()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("a", "星海 第2卷"),
            Book("b", "星海 第1卷"),
            Book("c", "星海")
        ]);

        var stack = Assert.Single(stacks);
        Assert.Equal(["b", "a"], stack.Members.Select(member => member.Id));
    }

    [Fact]
    public void AcceptsEnglishAndFileVolumeMarkers()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("a", "Saga Book 2"),
            Book("b", "Saga Vol. 1"),
            Book("c", "另一个故事", fileTitles: ["Saga Volume 3"])
        ]);

        var stack = Assert.Single(stacks);
        Assert.Equal(["b", "a", "c"], stack.Members.Select(member => member.Id));
    }

    [Fact]
    public void InfersKindleNumberedTitlesFromDeviceExports()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("v10", "金田一少年事件簿 - 10 金田一少年的殺人", authors: "天树征丸"),
            Book("v1", "金田一少年事件簿 - 01 歌剧院杀人事件", authors: "天树征丸"),
            Book("v9", "金田一少年事件簿 - 09 飞驒机关宅邸杀人事件", authors: "天树征丸")
        ]);

        var stack = Assert.Single(stacks);
        Assert.Equal("金田一少年事件簿", stack.Title);
        Assert.Equal(["v1", "v9", "v10"], stack.Members.Select(member => member.Id));
    }

    [Fact]
    public void OrdinalEditionsAreNotVolumeMarkers()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("a", "Handbook - 2nd Edition"),
            Book("b", "Handbook - 3rd Edition")
        ]);

        Assert.Empty(stacks);
    }

    [Fact]
    public void BareNumbersAreNotVolumeMarkers()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("a", "1984"),
            Book("b", "2001"),
            Book("c", "沙丘 2")
        ]);

        Assert.Empty(stacks);
    }

    [Fact]
    public void RequiresMoreThanOneDistinctIndexWithoutSeriesMetadata()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("a", "同一书名 Vol. 1"),
            Book("b", "同一书名 Vol. 1")
        ]);

        Assert.Empty(stacks);
    }

    [Fact]
    public void ExplicitSeriesMayCombineAuthorsButInferenceStaysAuthorScoped()
    {
        var explicitStacks = BookSeriesGrouping.Stacks([
            Book("a", "合集一", authors: "甲", series: "合集", seriesIndex: 1),
            Book("b", "合集二", authors: "乙", series: "合集", seriesIndex: 2)
        ]);
        Assert.Single(explicitStacks);

        var inferredStacks = BookSeriesGrouping.Stacks([
            Book("a", "同名 Vol. 1", authors: "甲"),
            Book("b", "同名 Vol. 2", authors: "乙")
        ]);
        Assert.Empty(inferredStacks);
    }

    [Fact]
    public void InferredVolumeJoinsExplicitSeriesForKnownAuthor()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("a", "系列一", authors: "甲", series: "系列", seriesIndex: 1),
            Book("b", "系列二", authors: "乙", series: "系列", seriesIndex: 2),
            Book("c", "系列 Vol. 3", authors: "甲")
        ]);

        var stack = Assert.Single(stacks);
        Assert.Equal(["a", "b", "c"], stack.Members.Select(member => member.Id));
    }

    [Fact]
    public void SingleExplicitVolumeIsNotStackable()
    {
        var stacks = BookSeriesGrouping.Stacks([
            Book("a", "独卷", series: "独卷系列", seriesIndex: 1)
        ]);

        Assert.Empty(stacks);
    }

    [Fact]
    public void InfersChineseNumeralsPositionalSuffixesAndSubtitles()
    {
        var chinese = BookSeriesGrouping.Stacks([
            Book("c11", "银河英雄传说 第十一卷"),
            Book("c1", "银河英雄传说 第一卷"),
            Book("c2", "银河英雄传说 卷二")
        ]);
        var chineseStack = Assert.Single(chinese);
        Assert.Equal("银河英雄传说", chineseStack.Title);
        Assert.Equal(["c1", "c2", "c11"], chineseStack.Members.Select(member => member.Id));

        var positional = BookSeriesGrouping.Stacks([
            Book("p3", "红楼梦（下）"),
            Book("p1", "红楼梦（上）"),
            Book("p2", "红楼梦（中）")
        ]);
        var positionalStack = Assert.Single(positional);
        Assert.Equal("红楼梦", positionalStack.Title);
        Assert.Equal(["p1", "p2", "p3"], positionalStack.Members.Select(member => member.Id));

        var subtitle = BookSeriesGrouping.Stacks([
            Book("s2", "哈利波特 第2册 密室"),
            Book("s1", "哈利波特 第1册 魔法石"),
            Book("s15", "哈利波特 第1.5话 番外")
        ]);
        var subtitleStack = Assert.Single(subtitle);
        Assert.Equal("哈利波特", subtitleStack.Title);
        Assert.Equal(["s1", "s15", "s2"], subtitleStack.Members.Select(member => member.Id));
    }

    [Fact]
    public void InfersBracketedVolumesWithoutMatchingFourDigitYears()
    {
        var bracketed = BookSeriesGrouping.Stacks([
            Book("b2", "某科学超电磁炮 [02]"),
            Book("b1", "某科学超电磁炮 (1)")
        ]);
        var stack = Assert.Single(bracketed);
        Assert.Equal(["b1", "b2"], stack.Members.Select(member => member.Id));

        var years = BookSeriesGrouping.Stacks([
            Book("y1", "世界简史 (1984)"),
            Book("y2", "世界简史 (2020)")
        ]);
        Assert.Empty(years);

        Assert.True(BookSeriesGrouping.TryInferVolume("鬼吹灯 前篇", out var name, out var idx));
        Assert.Equal("鬼吹灯", name);
        Assert.Equal(1d, idx);
    }
}
