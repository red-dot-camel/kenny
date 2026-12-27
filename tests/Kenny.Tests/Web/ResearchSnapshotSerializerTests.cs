using System.Buffers;
using System.Text.Json;
using Kenny.Core.Documents;
using Kenny.Core.Research;
using Kenny.Web.Components;

namespace Kenny.Tests.Web;

public sealed class ResearchSnapshotSerializerTests
{
    static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void A_full_result_page_is_restored_unchanged_and_fits_the_circuit_start()
    {
        var snapshot = Snapshot(correspondents: 400, seed: 1);
        var serializer = new ResearchSnapshotSerializer();
        var buffer = new ArrayBufferWriter<byte>();

        serializer.Persist(snapshot, buffer);
        var restored = serializer.Restore(new ReadOnlySequence<byte>(buffer.WrittenMemory));

        Assert.InRange(buffer.WrittenCount, 1, ResearchSnapshotSerializer.LargestPersisted);
        Assert.Equal(JsonSerializer.Serialize(snapshot, s_json), JsonSerializer.Serialize(restored, s_json));
    }

    [Fact]
    public void A_result_too_large_for_the_circuit_start_is_not_handed_over()
    {
        var serializer = new ResearchSnapshotSerializer();
        var buffer = new ArrayBufferWriter<byte>();

        serializer.Persist(Snapshot(correspondents: 20_000, seed: 2), buffer);

        Assert.Equal(0, buffer.WrittenCount);
        Assert.Null(serializer.Restore(ReadOnlySequence<byte>.Empty));
    }

    // Words from a large random vocabulary compress about like the text of letters, so the sizes are realistic.
    static ResearchWorkspaceSnapshot Snapshot(int correspondents, int seed)
    {
        var random = new Random(seed);
        var vocabulary = Enumerable.Range(0, 800).Select(_ =>
            new string([.. Enumerable.Range(0, random.Next(3, 14)).Select(_ => (char)('a' + random.Next(26)))])).ToArray();
        string Words(int count) => string.Join(' ', Enumerable.Range(0, count).Select(_ => vocabulary[random.Next(vocabulary.Length)]));
        IReadOnlyList<DocumentDetails.Label> Labels(int count) =>
            [.. Enumerable.Range(1, count).Select(id => new DocumentDetails.Label(id, Words(3)))];
        var previews = Enumerable.Range(0, 25).Select(index => new ResearchPreview(
            Guid.NewGuid(), Words(10), Words(25), new DateOnly(2025, 1 + (index % 12), 1), Words(3), Words(1), Guid.NewGuid(),
            new DocumentSearchHit.Passage(Guid.NewGuid(), 2, [new(Words(8), false), new(Words(1), true), new(Words(8), false)]) { MatchingPages = 3 },
            [Words(1), Words(1), Words(1)])).ToArray();
        return new(
            new ResearchWorkspaceState { Filters = new DocumentSearchRequest { Text = "Telekom Rechnung", TagIds = [3, 5] }, SelectedIds = [Guid.NewGuid()] },
            new ResearchFilterOptions(Labels(correspondents), Labels(25), Labels(60)),
            [new ResearchGroup(null, null, previews)],
            previews.Length,
            1234,
            DocumentSearchPrecision.DirectThenClose,
            [new ResearchSelectedDocument(Guid.NewGuid(), Words(5), 3, true)]);
    }
}
