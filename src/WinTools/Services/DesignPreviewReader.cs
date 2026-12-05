using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace WinTools.Services;

internal static class DesignPreviewReader
{
    private const int PsdHeaderLength = 26;
    private const int ThumbnailHeaderLength = 28;
    private const int MaxThumbnailBytes = 4 * 1024 * 1024;
    private const int MaxCompositeEdge = 2048;
    private const int MaxCompressedCompositeBytes = 192 * 1024 * 1024;

    internal sealed record PsdPreviewInfo(int Width, int Height, int Channels, int Bits, int Mode,
        byte[]? Thumbnail, long CompositeOffset);
    internal sealed record PsdComposite(int Width, int Height, byte[] Pixels);

    internal static bool HasPdfHeader(Stream stream)
    {
        Span<byte> header = stackalloc byte[8];
        return stream.ReadAtLeast(header, header.Length, false) == header.Length
            && header[..5].SequenceEqual("%PDF-"u8)
            && header[5] is >= (byte)'1' and <= (byte)'2'
            && header[6] == (byte)'.' && header[7] is >= (byte)'0' and <= (byte)'9';
    }

    internal static PsdPreviewInfo? ReadPsdInfo(Stream stream, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Span<byte> header = stackalloc byte[PsdHeaderLength];
        if (stream.ReadAtLeast(header, header.Length, false) != header.Length
            || !header[..4].SequenceEqual("8BPS"u8) || BinaryPrimitives.ReadUInt16BigEndian(header[4..]) != 1)
            return null;

        var channels = BinaryPrimitives.ReadUInt16BigEndian(header[12..]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(header[14..]);
        var width = BinaryPrimitives.ReadUInt32BigEndian(header[18..]);
        var bits = BinaryPrimitives.ReadUInt16BigEndian(header[22..]);
        var mode = BinaryPrimitives.ReadUInt16BigEndian(header[24..]);
        if (width is < 1 or > 30_000 || height is < 1 or > 30_000 || channels is < 1 or > 56) return null;

        // Adobe PSD: color mode data is followed by the image resources. Skip unrelated blocks by seeking.
        var fileEnd = stream.Length;
        if (!TryReadLength(stream, fileEnd, out var colorLength)) return null;
        stream.Position += colorLength;
        if (!TryReadLength(stream, fileEnd, out var resourcesLength)) return null;
        var resourcesEnd = stream.Position + resourcesLength;
        byte[]? jpeg = null;
        var hasMergedImage = true;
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

            if (id == 1057 && length >= 5)
            {
                stream.Position += 4; // Version Info: version followed by hasRealMergedData.
                hasMergedImage = stream.ReadByte() == 1;
            }
            else if (id == 1036 && jpeg == null && length >= ThumbnailHeaderLength)
            {
                stream.ReadExactly(thumbnail);
                var format = BinaryPrimitives.ReadUInt32BigEndian(thumbnail);
                var jpegLength = BinaryPrimitives.ReadUInt32BigEndian(thumbnail[20..]);
                if (format == 1 && jpegLength is >= 3 and <= MaxThumbnailBytes
                    && jpegLength <= length - ThumbnailHeaderLength)
                {
                    var candidate = new byte[jpegLength];
                    stream.ReadExactly(candidate);
                    if (candidate[0] == 0xff && candidate[1] == 0xd8 && candidate[2] == 0xff) jpeg = candidate;
                }
            }
            stream.Position = next;
        }
        stream.Position = resourcesEnd;
        var compositeOffset = hasMergedImage && TryReadLength(stream, fileEnd, out var layersLength)
            ? stream.Position + layersLength : -1;
        return new PsdPreviewInfo((int)width, (int)height, channels, bits, mode, jpeg, compositeOffset);
    }

    internal static PsdComposite? ReadPsdComposite(Stream stream, PsdPreviewInfo info, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var planes = info.Mode switch { 1 => 1, 3 => 3, _ => 0 };
        if (info.CompositeOffset < 0 || planes == 0 || info.Channels < planes || info.Bits is not (8 or 16))
            return null;

        stream.Position = info.CompositeOffset;
        Span<byte> compressionBytes = stackalloc byte[2];
        if (stream.ReadAtLeast(compressionBytes, 2, false) != 2) return null;
        var compression = BinaryPrimitives.ReadUInt16BigEndian(compressionBytes);
        if (compression > 3) return null;

        var stride = info.Width * (info.Bits / 8);
        var sourceBytes = (long)stride * info.Height * planes;
        // ZIP must inflate each row before it can reach the next one.
        if (compression is 2 or 3 && sourceBytes > MaxCompressedCompositeBytes) return null;
        if (compression == 0 && sourceBytes > stream.Length - stream.Position) return null;

        byte[]? lengths = null;
        if (compression == 1)
        {
            var tableBytes = info.Channels * info.Height * 2;
            if (tableBytes > stream.Length - stream.Position) return null;
            lengths = new byte[planes * info.Height * 2];
            stream.ReadExactly(lengths);
            stream.Position += tableBytes - lengths.Length;
        }

        using var zip = compression is 2 or 3 ? new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true) : null;
        var scale = Math.Min(1, MaxCompositeEdge / (double)Math.Max(info.Width, info.Height));
        var width = Math.Max(1, (int)Math.Round(info.Width * scale));
        var height = Math.Max(1, (int)Math.Round(info.Height * scale));
        var pixels = new byte[width * height * 4];
        var row = new byte[stride];
        var packed = lengths == null ? [] : new byte[ushort.MaxValue];

        for (var plane = 0; plane < planes; plane++)
        {
            var targetY = 0;
            for (var y = 0; y < info.Height; y++)
            {
                cancellation.ThrowIfCancellationRequested();
                var sampleRow = targetY < height && y == (int)(((2L * targetY + 1) * info.Height) / (2L * height));
                if (zip != null)
                {
                    zip.ReadExactly(row);
                    if (sampleRow && compression == 3) UndoPrediction(row, info.Bits);
                }
                else
                {
                    var bytes = lengths == null ? stride : BinaryPrimitives.ReadUInt16BigEndian(
                        lengths.AsSpan((plane * info.Height + y) * 2));
                    if (bytes > stream.Length - stream.Position) return null;
                    if (!sampleRow)
                    {
                        stream.Position += bytes;
                        continue;
                    }
                    if (lengths == null) stream.ReadExactly(row);
                    else
                    {
                        stream.ReadExactly(packed.AsSpan(0, bytes));
                        if (!UnpackRow(packed.AsSpan(0, bytes), row)) return null;
                    }
                }
                if (!sampleRow) continue;
                CopyPsdSamples(row, pixels.AsSpan(targetY * width * 4, width * 4), info.Width, info.Bits / 8, plane, planes);
                targetY++;
            }
        }

        return new PsdComposite(width, height, pixels);
    }

    private static void CopyPsdSamples(ReadOnlySpan<byte> row, Span<byte> pixels, int sourceWidth, int sampleSize, int plane, int planes)
    {
        var width = pixels.Length / 4;
        for (var x = 0; x < width; x++)
        {
            var sample = row[(int)(((2L * x + 1) * sourceWidth) / (2L * width)) * sampleSize];
            var offset = x * 4;
            if (planes == 1) pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = sample;
            else pixels[offset + 2 - plane] = sample;
            if (plane == 0) pixels[offset + 3] = 255;
        }
    }

    private static void UndoPrediction(Span<byte> row, int bits)
    {
        if (bits == 8)
        {
            for (var i = 1; i < row.Length; i++) row[i] = unchecked((byte)(row[i] + row[i - 1]));
            return;
        }
        var previous = BinaryPrimitives.ReadUInt16BigEndian(row);
        for (var i = 2; i < row.Length; i += 2)
        {
            var sample = row[i..];
            previous = unchecked((ushort)(previous + BinaryPrimitives.ReadUInt16BigEndian(sample)));
            BinaryPrimitives.WriteUInt16BigEndian(sample, previous);
        }
    }

    private static bool UnpackRow(ReadOnlySpan<byte> packed, Span<byte> row)
    {
        while (!packed.IsEmpty && !row.IsEmpty)
        {
            var code = unchecked((sbyte)packed[0]);
            packed = packed[1..];
            if (code == -128) continue;
            var count = code >= 0 ? code + 1 : 1 - code;
            if (count > row.Length) return false;
            if (code >= 0)
            {
                if (count > packed.Length) return false;
                packed[..count].CopyTo(row);
                packed = packed[count..];
            }
            else
            {
                if (packed.IsEmpty) return false;
                row[..count].Fill(packed[0]);
                packed = packed[1..];
            }
            row = row[count..];
        }
        return row.IsEmpty;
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
