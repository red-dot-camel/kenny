using Kenny.Core.Documents;

namespace Kenny.Tests.Data;

public sealed class PageChunkerTests
{
    [Fact]
    public void Short_text_is_one_trimmed_chunk()
    {
        var chunk = Assert.Single(PageChunker.Split("  Hello world.  \n"));

        Assert.Equal(new PageChunker.Chunk(2, 12), chunk);
    }

    [Fact]
    public void Blank_text_has_no_chunks() => Assert.Empty(PageChunker.Split(" \n\t"));

    [Fact]
    public void Long_text_is_covered_by_bounded_overlapping_chunks_that_break_between_words()
    {
        var text = string.Join(" ", Enumerable.Range(0, 2_000).Select(i => "word" + i));

        var chunks = PageChunker.Split(text);

        Assert.True(chunks.Count > 3);
        Assert.All(chunks, c => Assert.InRange(c.Length, 1, PageChunker.TargetLength));
        Assert.Equal(0, chunks[0].Start);
        Assert.Equal(text.Length, chunks[^1].Start + chunks[^1].Length);
        for (var i = 1; i < chunks.Count; i++)
        {
            Assert.True(chunks[i].Start > chunks[i - 1].Start);
            Assert.True(chunks[i].Start <= chunks[i - 1].Start + chunks[i - 1].Length);
            Assert.True(chunks[i].Start == 0 || text[chunks[i].Start - 1] == ' ');
        }
    }

    [Fact]
    public void Text_without_spaces_is_cut_without_splitting_a_surrogate_pair()
    {
        var text = string.Concat(Enumerable.Repeat("\U0001F600", 2_000));

        var chunks = PageChunker.Split(text);

        Assert.All(chunks, c =>
        {
            Assert.False(char.IsLowSurrogate(text[c.Start]));
            Assert.False(char.IsHighSurrogate(text[c.Start + c.Length - 1]));
        });
    }
}
