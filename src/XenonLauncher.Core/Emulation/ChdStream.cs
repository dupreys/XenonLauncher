using System.IO.Compression;
using SharpCompress.Compressors.LZMA;

namespace XenonLauncher.Core.Emulation;

/// <summary>
/// A read-only view of a CD image stored as .chd (version 5, the compressed map, CD codecs "cdlz" and "cdzl"): the first track as a plain stream of
/// raw 2352-byte sectors, so the disc's files can be read like in a .bin. Audio hunks (FLAC) and parent files are not supported; null from <see cref="Open"/>.
/// </summary>
internal sealed class ChdStream : Stream
{
    private const int Frame = 2448, Raw = 2352;
    private readonly FileStream _fs;
    private readonly uint[] _codecs;
    private readonly int _hunkBytes, _framesPerHunk;
    private readonly (byte Type, uint Length, ulong Offset)[] _map;
    private readonly long _length;
    private int _cachedHunk = -1;
    private byte[]? _cache;
    private long _pos;

    private ChdStream(FileStream fs, uint[] codecs, int hunkBytes, (byte, uint, ulong)[] map)
    {
        _fs = fs; _codecs = codecs; _hunkBytes = hunkBytes; _framesPerHunk = hunkBytes / Frame; _map = map;
        _length = (long)map.Length * _framesPerHunk * Raw;
    }

    public static ChdStream? Open(string path)
    {
        FileStream? fs = null;
        try
        {
            fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var h = new byte[124];
            if (fs.Read(h, 0, 124) != 124 || System.Text.Encoding.ASCII.GetString(h, 0, 8) != "MComprHD" || Be32(h, 12) != 5) { fs.Dispose(); return null; }
            var codecs = new[] { Be32(h, 16), Be32(h, 20), Be32(h, 24), Be32(h, 28) };
            if (codecs[0] == 0) { fs.Dispose(); return null; } // uncompressed map
            var logical = (long)Be64(h, 32);
            var mapOffset = (long)Be64(h, 40);
            var hunkBytes = (int)Be32(h, 56);
            if (hunkBytes <= 0 || hunkBytes % Frame != 0 || hunkBytes > 1 << 20 || logical <= 0) { fs.Dispose(); return null; }
            var hunkCount = (int)((logical + hunkBytes - 1) / hunkBytes);
            var map = ReadMap(fs, mapOffset, hunkCount, hunkBytes);
            if (map is null) { fs.Dispose(); return null; }
            return new ChdStream(fs, codecs, hunkBytes, map);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or IndexOutOfRangeException or ArgumentException)
        {
            fs?.Dispose();
            return null;
        }
    }

    private static uint Be32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
    private static ulong Be64(byte[] b, int o) => (ulong)Be32(b, o) << 32 | Be32(b, o + 4);

    // ---- map -------------------------------------------------------------------------------------------------------------

    private sealed class Bits
    {
        private readonly byte[] _d; private int _at; private int _bit;
        public Bits(byte[] d) { _d = d; }
        public uint Read(int n)
        {
            uint v = 0;
            for (var i = 0; i < n; i++)
            {
                var b = _at < _d.Length ? (_d[_at] >> (7 - _bit)) & 1 : 0;
                v = v << 1 | (uint)b;
                if (++_bit == 8) { _bit = 0; _at++; }
            }
            return v;
        }
    }

    private static (byte, uint, ulong)[]? ReadMap(FileStream fs, long offset, int hunks, int hunkBytes)
    {
        var head = new byte[16];
        fs.Position = offset;
        if (fs.Read(head, 0, 16) != 16) return null;
        var mapBytes = (int)Be32(head, 0);
        var first = (ulong)head[4] << 40 | (ulong)head[5] << 32 | (ulong)head[6] << 24 | (ulong)head[7] << 16 | (ulong)head[8] << 8 | head[9];
        int lengthBits = head[12], selfBits = head[13];
        if (mapBytes <= 0 || mapBytes > 64 * 1024 * 1024) return null;
        var data = new byte[mapBytes];
        if (fs.Read(data, 0, mapBytes) != mapBytes) return null;
        var bits = new Bits(data);

        // the Huffman tree of the 16 compression-type codes, in run-length form (4 bits per length for 8-bit codes)
        const int numCodes = 16, numBits = 4;
        var lens = new int[numCodes];
        for (var node = 0; node < numCodes;)
        {
            var n = (int)bits.Read(numBits);
            if (n != 1) { lens[node++] = n; continue; }
            n = (int)bits.Read(numBits);
            if (n == 1) { lens[node++] = 1; continue; }
            var rep = (int)bits.Read(numBits) + 3;
            for (var i = 0; i < rep && node < numCodes; i++) lens[node++] = n;
        }
        var histo = new int[33];
        foreach (var l in lens) if (l is > 0 and <= 32) histo[l]++;
        uint start = 0;
        for (var len = 32; len >= 1; len--) { var next = (start + (uint)histo[len]) >> 1; histo[len] = (int)start; start = next; }
        var table = new Dictionary<int, int>();
        for (var sym = 0; sym < numCodes; sym++)
            if (lens[sym] > 0) table[lens[sym] << 16 | histo[lens[sym]]++] = sym;
        int Decode()
        {
            var code = 0;
            for (var len = 1; len <= 8; len++)
            {
                code = code << 1 | (int)bits.Read(1);
                if (table.TryGetValue(len << 16 | code, out var s)) return s;
            }
            throw new InvalidDataException("map");
        }

        var types = new byte[hunks];
        var rep2 = 0; byte last = 0;
        for (var i = 0; i < hunks; i++)
        {
            if (rep2 > 0) { types[i] = last; rep2--; continue; }
            var v = Decode();
            if (v == 7) { types[i] = last; rep2 = 2 + Decode(); }
            else if (v == 8) { types[i] = last; rep2 = 2 + 16 + (Decode() << 4); rep2 += Decode(); }
            else types[i] = last = (byte)v;
        }

        var map = new (byte, uint, ulong)[hunks];
        var cur = first; ulong lastSelf = 0;
        for (var i = 0; i < hunks; i++)
        {
            var t = types[i];
            switch (t)
            {
                case <= 3:
                    { var length = bits.Read(lengthBits); map[i] = (t, length, cur); cur += length; bits.Read(16); break; }
                case 4:
                    { map[i] = (4, (uint)hunkBytes, cur); cur += (ulong)hunkBytes; bits.Read(16); break; }
                case 5:
                    { lastSelf = bits.Read(selfBits); map[i] = (5, 0, lastSelf); break; }
                case 9: map[i] = (5, 0, lastSelf); break;
                case 10: lastSelf++; map[i] = (5, 0, lastSelf); break;
                default: return null; // parent files
            }
        }
        return map;
    }

    // ---- hunks -----------------------------------------------------------------------------------------------------------

    /// <summary>The hunk's sectors as raw 2352-byte frames, one after the other.</summary>
    private byte[]? Hunk(int index, int depth = 0)
    {
        if (index == _cachedHunk) return _cache;
        if (index < 0 || index >= _map.Length || depth > 8) return null;
        var (type, length, offset) = _map[index];
        byte[]? result = null;
        if (type == 5) result = Hunk((int)offset, depth + 1);
        else
        {
            var src = new byte[type == 4 ? _hunkBytes : length];
            _fs.Position = (long)offset;
            if (_fs.Read(src, 0, src.Length) != src.Length) return null;
            if (type == 4)
            {
                result = new byte[_framesPerHunk * Raw];
                for (var f = 0; f < _framesPerHunk; f++) Buffer.BlockCopy(src, f * Frame, result, f * Raw, Raw);
            }
            else
            {
                var codec = _codecs[type];
                var tag = $"{(char)(codec >> 24)}{(char)(codec >> 16 & 0xFF)}{(char)(codec >> 8 & 0xFF)}{(char)(codec & 0xFF)}";
                result = tag is "cdlz" or "cdzl" ? CdBase(src, tag == "cdlz") : null;
            }
        }
        if (result is not null) { _cachedHunk = index; _cache = result; }
        return result;
    }

    private byte[]? CdBase(byte[] src, bool lzma)
    {
        var ecc = (_framesPerHunk + 7) / 8;
        var width = _hunkBytes < 65536 ? 2 : 3;
        if (src.Length < ecc + width) return null;
        var baseLen = src[ecc] << 8 | src[ecc + 1];
        if (width == 3) baseLen = baseLen << 8 | src[ecc + 2];
        var at = ecc + width;
        if (baseLen <= 0 || at + baseLen > src.Length) return null;
        var outLen = _framesPerHunk * Raw;
        var output = new byte[outLen];
        using var input = new MemoryStream(src, at, baseLen);
        Stream decoder = lzma
            ? new LzmaStream(new byte[] { 0x5D, 0x00, 0x00, 0x01, 0x00 }, input, baseLen, outLen)
            : new DeflateStream(input, CompressionMode.Decompress);
        using (decoder)
        {
            var done = 0;
            while (done < outLen) { var n = decoder.Read(output, done, outLen - done); if (n <= 0) break; done += n; }
            if (done < outLen) return null;
        }
        return output;
    }

    // ---- Stream ----------------------------------------------------------------------------------------------------------

    public override int Read(byte[] buffer, int offset, int count)
    {
        var total = 0;
        var perHunk = (long)_framesPerHunk * Raw;
        while (count > 0 && _pos < _length)
        {
            var hunk = Hunk((int)(_pos / perHunk));
            if (hunk is null) throw new IOException("chd");
            var inside = (int)(_pos % perHunk);
            var n = Math.Min(count, hunk.Length - inside);
            Buffer.BlockCopy(hunk, inside, buffer, offset, n);
            offset += n; count -= n; total += n; _pos += n;
        }
        return total;
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _length;
    public override long Position { get => _pos; set => _pos = value; }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => _pos = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _pos + offset, _ => _length + offset };
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) _fs.Dispose(); base.Dispose(disposing); }
}
