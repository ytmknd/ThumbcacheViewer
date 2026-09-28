using System.Buffers.Binary;
using System.Text;

namespace ThumbcacheViewer;

internal static class ThumbcacheParser
{
    private const uint Signature = 0x4D4D4D43; // CMMM
    private const int MaxIdentifierBytes = 16 * 1024;

    public static List<ThumbcacheEntry> Parse(string path, CancellationToken cancellationToken = default)
    {
        using var stream = OpenShared(path);
        if (stream.Length < 24)
            throw new InvalidDataException("ファイルヘッダが短すぎます。");

        Span<byte> header = stackalloc byte[28];
        stream.ReadExactly(header[..(int)Math.Min(stream.Length, header.Length)]);
        if (ReadUInt32(header, 0) != Signature)
            throw new InvalidDataException("CMMM ファイルではありません。");

        uint version = ReadUInt32(header, 4);
        if (version is not (0x14 or 0x15 or 0x1A or 0x1F or 0x20))
            throw new InvalidDataException($"未対応のバージョン: 0x{version:X}");

        bool modern = version >= 0x1A;
        int fixedSize = version == 0x15 ? 48 : 56;
        long firstOffset = ReadUInt32(header, modern ? 0x10 : 0x0C);
        long availableOffset = ReadUInt32(header, modern ? 0x14 : 0x10);
        long headerSize = modern ? 28 : 24;
        long scanEnd = availableOffset > firstOffset && availableOffset <= stream.Length
            ? availableOffset : stream.Length;
        long position = firstOffset >= headerSize && firstOffset < scanEnd ? firstOffset : headerSize;

        var entries = new List<ThumbcacheEntry>();
        while (position <= scanEnd - fixedSize)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (TryReadEntry(stream, path, version, fixedSize, position, scanEnd,
                    out var entry, out long nextPosition))
            {
                if (entry is not null)
                    entries.Add(entry);
                position = nextPosition;
            }
            else
            {
                long found = FindSignature(stream, position + 1, scanEnd, cancellationToken);
                if (found < 0)
                    break;
                position = found;
            }
        }
        return entries;
    }

    public static byte[] ReadImage(ThumbcacheEntry entry)
    {
        using var stream = OpenShared(entry.DatabasePath);
        if (entry.DataOffset < 0 || entry.DataSize < 1 ||
            entry.DataOffset > stream.Length - entry.DataSize)
            throw new InvalidDataException("画像データがファイル範囲外です。");
        stream.Position = entry.DataOffset;
        var bytes = new byte[entry.DataSize];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static FileStream OpenShared(string path) => new(path, FileMode.Open, FileAccess.Read,
        FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.SequentialScan);

    private static bool TryReadEntry(FileStream stream, string path, uint version, int fixedSize,
        long position, long scanEnd, out ThumbcacheEntry? entry, out long nextPosition)
    {
        entry = null;
        nextPosition = position;
        Span<byte> header = stackalloc byte[56];
        stream.Position = position;
        stream.ReadExactly(header[..fixedSize]);
        if (ReadUInt32(header, 0) != Signature)
            return false;

        uint entrySize = ReadUInt32(header, 4);
        if (entrySize < fixedSize || entrySize > scanEnd - position)
            return false;

        int identifierField = version == 0x14 ? 24 : 16;
        uint identifierSize = ReadUInt32(header, identifierField);
        uint paddingSize = ReadUInt32(header, identifierField + 4);
        uint dataSize = ReadUInt32(header, identifierField + 8);
        long payloadSize = (long)identifierSize + paddingSize + dataSize;
        if (identifierSize % 2 != 0 || payloadSize > entrySize - fixedSize || dataSize > int.MaxValue)
            return false;

        nextPosition = position + entrySize;
        if (dataSize == 0)
            return true;

        long dataOffset = position + fixedSize + identifierSize + paddingSize;
        Span<byte> magic = stackalloc byte[4];
        if (dataSize < magic.Length)
            return true;
        stream.Position = dataOffset;
        stream.ReadExactly(magic);
        ThumbnailFormat? format = magic[0] == 'B' && magic[1] == 'M' ? ThumbnailFormat.Bmp
            : magic[0] == 0xFF && magic[1] == 0xD8 && magic[2] == 0xFF ? ThumbnailFormat.Jpeg
            : magic.SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }) ? ThumbnailFormat.Png
            : null;
        if (format is null)
            return true;

        string identifier = string.Empty;
        if (identifierSize is > 0 and <= MaxIdentifierBytes)
        {
            byte[] id = new byte[(int)identifierSize];
            stream.Position = position + fixedSize;
            stream.ReadExactly(id);
            identifier = Encoding.Unicode.GetString(id).TrimEnd('\0');
        }

        int width = version >= 0x1A ? SafeDimension(ReadUInt32(header, 28)) : 0;
        int height = version >= 0x1A ? SafeDimension(ReadUInt32(header, 32)) : 0;
        entry = new ThumbcacheEntry(path, ReadUInt64(header, 8), position, dataOffset,
            (int)dataSize, format.Value, width, height, identifier);
        return true;
    }

    private static int SafeDimension(uint value) => value <= int.MaxValue ? (int)value : 0;
    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(offset, 4));
    private static ulong ReadUInt64(ReadOnlySpan<byte> bytes, int offset) =>
        BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(offset, 8));

    private static long FindSignature(FileStream stream, long start, long end,
        CancellationToken cancellationToken)
    {
        byte[] buffer = new byte[64 * 1024 + 3];
        long position = start;
        int carry = 0;
        while (position < end)
        {
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = position;
            int count = stream.Read(buffer, carry, (int)Math.Min(64 * 1024, end - position));
            if (count == 0)
                break;
            int total = carry + count;
            for (int i = 0; i <= total - 4; i++)
            {
                if (buffer[i] == 'C' && buffer[i + 1] == 'M' &&
                    buffer[i + 2] == 'M' && buffer[i + 3] == 'M')
                    return position - carry + i;
            }
            carry = Math.Min(3, total);
            Array.Copy(buffer, total - carry, buffer, 0, carry);
            position += count;
        }
        return -1;
    }
}
