using System.Buffers;
using System.ComponentModel.DataAnnotations.Schema;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Kenny.Core.Jobs;
using Microsoft.AspNetCore.Components;

namespace Kenny.Web.Components;

/// <summary>
/// Hands a prerendered inbox to the interactive view in a compact form that fits the 32 KB message that starts a Blazor
/// circuit. Data Protection encrypts it afterwards.
/// </summary>
public sealed class InboxSnapshotSerializer : PersistentComponentStateSerializer<JobInboxSnapshot>
{
    /// <summary>Larger inboxes are not handed over: encrypted and in Base64 they could exceed the circuit's message size.</summary>
    public const int LargestPersisted = 16 * 1024;

    // Unmapped job properties are aliases of stored ones; restoring them could overwrite the values they stand for.
    static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                info =>
                {
                    if (info.Type != typeof(Job))
                        return;
                    foreach (var property in info.Properties.Where(p =>
                        p.AttributeProvider?.IsDefined(typeof(NotMappedAttribute), inherit: true) == true).ToList())
                        info.Properties.Remove(property);
                },
            },
        },
    };

    public override void Persist(JobInboxSnapshot value, IBufferWriter<byte> writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        var json = JsonSerializer.SerializeToUtf8Bytes(value, s_json);
        var compressed = new byte[BrotliEncoder.GetMaxCompressedLength(json.Length)];
        if (BrotliEncoder.TryCompress(json, compressed, out var written, quality: 5, window: 22) && written <= LargestPersisted)
            writer.Write(compressed.AsSpan(0, written));
    }

    public override JobInboxSnapshot Restore(ReadOnlySequence<byte> data)
    {
        // Nothing was handed over, so the interactive view loads the inbox itself.
        if (data.IsEmpty)
            return null!;
        using var brotli = new BrotliStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
        return JsonSerializer.Deserialize<JobInboxSnapshot>(brotli, s_json)
            ?? throw new InvalidDataException("The prerendered inbox is empty.");
    }
}
