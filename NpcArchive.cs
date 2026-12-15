#nullable enable

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace SilverpineMods.QOLNPCSelector;

// Read Silverpine's VersionSafeStorage fields without constructing a definition,
// scheduling ActionQueue callbacks, or reserializing unrelated mod data.
internal sealed class NpcArchive
{
    private const int Limit = 64 * 1024 * 1024;
    private readonly byte[] source;
    private readonly byte[] payload;
    private readonly int offset, length, countOffset, fieldsEnd, flag = -1;
    private readonly bool compressed;
    internal string PlayerName { get; } = "";

    internal NpcArchive(byte[] file, string filename)
    {
        source = file;
        using var outer = Reader(file);
        string? version = null;
        foreach (var field in Fields(outer))
        {
            switch (field.key)
            {
                case "version" when field.type == 3:
                    version = field.text;
                    break;
                case "hash" when field.type == 2:
                    int hash = BitConverter.ToInt32(file, field.start);
                    if (hash != -1 && hash != filename.GetHashCode())
                        throw new InvalidDataException("The SILC filename has changed: " + filename);
                    break;
                case "definition" when field.type == 7:
                    offset = field.start + sizeof(int);
                    length = BitConverter.ToInt32(file, field.start);
                    break;
                case "version": case "hash": case "definition":
                    throw new InvalidDataException("Unexpected SILC field type for " + field.key);
            }
        }
        if (version == null || length <= 0 || length > Limit
            || !Version.TryParse(version.Substring(version.LastIndexOf(' ') + 1), out var parsed))
            throw new InvalidDataException("Invalid or unsupported SILC header in " + filename);

        compressed = parsed.Major > 1 || (parsed.Major == 1 && parsed.Minor >= 7);
        var block = file.AsSpan(offset, length);
        payload = compressed ? Decode(block) : block.ToArray();
        using var inner = Reader(payload);
        if (inner.ReadString() != "CustomContentDefinition_NPC")
            throw new InvalidDataException("Expected an NPC definition in " + filename);
        countOffset = (int)inner.BaseStream.Position;
        foreach (var field in Fields(inner))
        {
            if (field.key == "enabled")
            {
                if (field.type != 0 || payload[field.start] > 1)
                    throw new InvalidDataException("Invalid NPC Enabled field.");
                flag = field.start;
            }
            if (field.key == "customPlayerCharacterDefinitionName")
                PlayerName = field.text ?? throw new InvalidDataException("Invalid player link.");
        }
        fieldsEnd = (int)inner.BaseStream.Position;
    }

    internal byte[] WithEnabled(bool value)
    {
        byte[] data = payload;
        if (flag >= 0)
        {
            if ((payload[flag] != 0) == value) return source;
            data = (byte[])payload.Clone();
            data[flag] = (byte)(value ? 1 : 0);
        }
        else
        {
            // Legacy NPCs default to enabled when the key is absent.
            if (value) return source;
            using var expanded = new MemoryStream();
            using var writer = new BinaryWriter(expanded);
            writer.Write(payload, 0, fieldsEnd);
            writer.Write("enabled");
            writer.Write((byte)0);
            writer.Write(value);
            writer.Write(payload, fieldsEnd, payload.Length - fieldsEnd);
            data = expanded.ToArray();
            data[countOffset] = checked((byte)(data[countOffset] + 1));
        }

        int size = data.Length;
        if (compressed)
        {
            var buffer = new byte[BrotliEncoder.GetMaxCompressedLength(size)];
            if (!BrotliEncoder.TryCompress(data, buffer, out size, 4, 22))
                throw new InvalidDataException("Could not compress the NPC definition.");
            data = buffer;
        }
        var result = new byte[checked(source.Length - length + size)];
        Buffer.BlockCopy(source, 0, result, 0, offset - sizeof(int));
        BitConverter.TryWriteBytes(result.AsSpan(offset - sizeof(int)), size);
        Buffer.BlockCopy(data, 0, result, offset, size);
        Buffer.BlockCopy(source, offset + length, result, offset + size, source.Length - offset - length);
        return result;
    }

    private static BinaryReader Reader(byte[] data) =>
        new(new MemoryStream(data, writable: false), new UTF8Encoding(false, true));

    private static IEnumerable<(string key, byte type, int start, string? text)> Fields(BinaryReader reader)
    {
        var stream = reader.BaseStream;
        int count = reader.ReadByte();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            string key = reader.ReadString();
            if (!seen.Add(key)) throw new InvalidDataException("Duplicate SILC field: " + key);
            byte type = reader.ReadByte();
            int start = (int)stream.Position;
            string? text = null;
            int skip = type switch
            {
                0 => 1, 1 or 2 => 4, 3 => 0, 4 => 16, 5 or 6 => 8,
                7 => reader.ReadInt32(),
                _ => throw new InvalidDataException("Unknown SILC field type for " + key)
            };
            if (skip < 0 || skip > stream.Length - stream.Position)
                throw new InvalidDataException("Invalid SILC field length for " + key);
            if (type == 3) text = reader.ReadString();
            else stream.Position += skip;
            yield return (key, type, start, text);
        }
    }

    private static byte[] Decode(ReadOnlySpan<byte> data)
    {
        using var decoder = new BrotliDecoder();
        var output = new byte[Math.Min(Limit, Math.Max(4096, data.Length * 3))];
        int total = 0;
        while (true)
        {
            var status = decoder.Decompress(data, output.AsSpan(total), out int consumed, out int written);
            total += written;
            data = data.Slice(consumed);
            if (status == OperationStatus.Done && data.IsEmpty)
            {
                Array.Resize(ref output, total);
                return output;
            }
            if (status != OperationStatus.DestinationTooSmall || output.Length == Limit)
                throw new InvalidDataException("Invalid, truncated or oversized Brotli NPC data.");
            Array.Resize(ref output, Math.Min(Limit, output.Length * 2));
        }
    }
}
