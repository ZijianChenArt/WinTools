using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;

namespace WinTools.Services;

internal static class DesignPreviewReader
{
    private const int PsdHeaderLength = 26;
    private const int ThumbnailHeaderLength = 28;
    private const int MaxThumbnailBytes = 4 * 1024 * 1024;

    internal static bool HasPdfHeader(Stream stream)
    {
        Span<byte> header = stackalloc byte[8];
        return stream.ReadAtLeast(header, header.Length, false) == header.Length
            && header[..5].SequenceEqual("%PDF-"u8)
            && header[5] is >= (byte)'1' and <= (byte)'2'
            && header[6] == (byte)'.' && header[7] is >= (byte)'0' and <= (byte)'9';
    }

    internal static byte[]? ReadPsdThumbnail(Stream stream, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Span<byte> header = stackalloc byte[PsdHeaderLength];
        if (stream.ReadAtLeast(header, header.Length, false) != header.Length
            || !header[..4].SequenceEqual("8BPS"u8) || BinaryPrimitives.ReadUInt16BigEndian(header[4..]) != 1)
            return null;

        // Adobe PSD: color mode data is followed by the image resources. Skip unrelated blocks by seeking.
        var fileEnd = stream.Length;
        if (!TryReadLength(stream, fileEnd, out var colorLength)) return null;
        stream.Position += colorLength;
        if (!TryReadLength(stream, fileEnd, out var resourcesLength)) return null;
        var resourcesEnd = stream.Position + resourcesLength;
        Span<byte> resource = stackalloc byte[6];
        Span<byte> thumbnail = stackalloc byte[ThumbnailHeaderLength];
        while (resourcesEnd - stream.Position >= resource.Length + 1)
        {
            cancellation.ThrowIfCancellationRequested();
            stream.ReadExactly(resource);
            if (!resource[..4].SequenceEqual("8BIM"u8)) break;
            var id = BinaryPrimitives.ReadUInt16BigEndian(resource[4..]);
            var nameLength = stream.ReadByte();
            stream.Position += nameLength + ((nameLength + 1) & 1);
            if (!TryReadLength(stream, resourcesEnd, out var length)) break;
            var next = stream.Position + length + (length & 1);
            if (next > resourcesEnd) break;

            if (id == 1036 && length >= ThumbnailHeaderLength)
            {
                stream.ReadExactly(thumbnail);
                var format = BinaryPrimitives.ReadUInt32BigEndian(thumbnail);
                var jpegLength = BinaryPrimitives.ReadUInt32BigEndian(thumbnail[20..]);
                if (format == 1 && jpegLength is >= 3 and <= MaxThumbnailBytes
                    && jpegLength <= length - ThumbnailHeaderLength)
                {
                    var jpeg = new byte[jpegLength];
                    stream.ReadExactly(jpeg);
                    if (jpeg[0] == 0xff && jpeg[1] == 0xd8 && jpeg[2] == 0xff) return jpeg;
                }
            }
            stream.Position = next;
        }
        return null;
    }

    private static bool TryReadLength(Stream stream, long end, out uint length)
    {
        length = 0;
        Span<byte> bytes = stackalloc byte[4];
        if (end - stream.Position < bytes.Length) return false;
        stream.ReadExactly(bytes);
        length = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        return length <= end - stream.Position;
    }
}
