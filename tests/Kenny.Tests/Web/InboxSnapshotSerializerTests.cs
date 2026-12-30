using System.Buffers;
using Kenny.Core.Jobs;
using Kenny.Core.Ocr;
using Kenny.Web.Components;

namespace Kenny.Tests.Web;

public sealed class InboxSnapshotSerializerTests
{
    [Fact]
    public void A_handed_over_inbox_keeps_the_stored_job_values_behind_compatibility_aliases()
    {
        var failed = Job(JobState.Failed, 0);
        failed.OcrProblem = OcrProblem.ToolFailed;
        failed.OcrCharacters = 1234;
        var serializer = new InboxSnapshotSerializer();
        var buffer = new ArrayBufferWriter<byte>();

        serializer.Persist(new JobInboxSnapshot([Job(JobState.Review, 1)], [], [failed], []), buffer);
        var restored = serializer.Restore(new ReadOnlySequence<byte>(buffer.WrittenMemory));

        Assert.InRange(buffer.WrittenCount, 1, InboxSnapshotSerializer.LargestPersisted);
        Assert.Equal(2, restored.NeedsYouCount);
        var job = Assert.Single(restored.Recovery);
        Assert.Equal(failed.Id, job.Id);
        Assert.Equal(OcrProblem.ToolFailed, job.OcrProblem);
        Assert.Equal(1234, job.OcrCharacters);
    }

    [Fact]
    public void An_inbox_too_large_for_the_circuit_start_is_not_handed_over()
    {
        var serializer = new InboxSnapshotSerializer();
        var buffer = new ArrayBufferWriter<byte>();

        serializer.Persist(new JobInboxSnapshot([.. Enumerable.Range(0, 5_000).Select(i => Job(JobState.Review, i))], [], [], []), buffer);

        Assert.Equal(0, buffer.WrittenCount);
        Assert.Null(serializer.Restore(ReadOnlySequence<byte>.Empty));
    }

    static Job Job(JobState state, int index) => new()
    {
        Id = JobFolders.NewId(),
        User = "tester",
        Scanner = "Synthetic scanner",
        Preset = "page-by-page",
        State = state,
        OriginalFileName = $"synthetic-{index}-{Guid.NewGuid()}.pdf",
        OriginalSha256 = Convert.ToHexString(Guid.NewGuid().ToByteArray()),
        Created = DateTimeOffset.UnixEpoch.AddMinutes(index),
        Updated = DateTimeOffset.UnixEpoch.AddMinutes(index),
    };
}
