using System.Buffers;
using System.IO.Compression;
using System.Text.Json;
using Kenny.Core.Research;
using Microsoft.AspNetCore.Components;

namespace Kenny.Web.Components;

/// <summary>
/// Hands the prerendered Research result to the interactive page in a compact form. The JSON of a result page with its
/// filter lists is tens of kilobytes; compressed it fits the 32 KB message that starts a Blazor circuit and adds little to
/// the page. Data Protection encrypts the result afterwards.
/// </summary>
public sealed class ResearchSnapshotSerializer : PersistentComponentStateSerializer<ResearchWorkspaceSnapshot>
{
    /// <summary>Larger results are not handed over: encrypted and in Base64 they could exceed the circuit's message size.</summary>
    public const int LargestPersisted = 16 * 1024;

    static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public override void Persist(ResearchWorkspaceSnapshot value, IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var json = JsonSerializer.SerializeToUtf8Bytes(value, s_json);
        var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(json.Length)];
        if (BrotliEncoder.TryCompress(json, compressed, out var written, quality: 5, window: 22) && written <= LargestPersisted)
            writer.Write(compressed.AsSpan(0, written));
    }

    public override ResearchWorkspaceSnapshot Restore(ReadOnlySequence<byte> data)
    {
        // Nothing was handed over, so the interactive page searches again.
        if (data.IsEmpty)
            return null!;
        using var brotli = new BrotliStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<ResearchWorkspaceSnapshot>(brotli, s_json)
            ?? throw new InvalidDataException("The prerendered Research result is empty.");
    }
}
