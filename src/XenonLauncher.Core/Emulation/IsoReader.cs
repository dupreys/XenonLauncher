using System.Text;

namespace XenonLauncher.Core.Emulation;

/// <summary>Reads files of an ISO 9660 disc image: a plain .iso (2048-byte sectors) or a raw .bin (2352-byte sectors, mode 1 or mode 2).</summary>
internal sealed class IsoReader : IDisposable
{
    private readonly Stream _fs;
    private readonly int _sector;
    private readonly int _skip;
    private readonly uint _rootLba;
    private readonly uint _rootSize;

    private IsoReader(Stream fs, int sector, int skip, uint rootLba, uint rootSize)
    { _fs = fs; _sector = sector; _skip = skip; _rootLba = rootLba; _rootSize = rootSize; }

    public static IsoReader? Open(string path)
    {
        Stream? fs = null;
        try
        {
            if (path.EndsWith(".chd", StringComparison.OrdinalIgnoreCase)) fs = ChdStream.Open(path);
            else fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs is null) return null;
            foreach (var (sector, skip) in new[] { (2048, 0), (2352, 16), (2352, 24) })
            {
                var buf = new byte[2048];
                var pos = 16L * sector + skip;
                if (pos + 2048 > fs.Length) continue;
                fs.Position = pos;
                if (fs.Read(buf, 0, 2048) != 2048) continue;
                if (buf[0] == 1 && Encoding.ASCII.GetString(buf, 1, 5) == "CD001")
                    return new IsoReader(fs, sector, skip, BitConverter.ToUInt32(buf, 158), BitConverter.ToUInt32(buf, 166));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { }
        fs?.Dispose();
        return null;
    }

    private byte[]? Read(uint lba, uint size)
    {
        if (size > 64 * 1024 * 1024) return null;
        var data = new byte[size];
        var done = 0;
        var buf = new byte[2048];
        for (var s = 0L; done < data.Length; s++)
        {
            _fs.Position = (lba + s) * _sector + _skip;
            if (_fs.Read(buf, 0, 2048) != 2048) return null;
            var n = Math.Min(2048, data.Length - done);
            Buffer.BlockCopy(buf, 0, data, done, n);
            done += n;
        }
        return data;
    }

    /// <summary>The file at that path (folder names then the file name, any case, ";1" version ignored).</summary>
    public byte[]? ReadFile(params string[] path)
    {
        var lba = _rootLba;
        var size = _rootSize;
        for (var depth = 0; depth < path.Length; depth++)
        {
            if (size == 0 || size > 4_000_000) return null;
            var dir = Read(lba, size);
            if (dir is null) return null;
            var found = false;
            var at = 0;
            while (at < dir.Length)
            {
                var len = dir[at];
                if (len == 0) { at = (at / 2048 + 1) * 2048; continue; }
                if (at + len > dir.Length) break;
                var name = Encoding.ASCII.GetString(dir, at + 33, dir[at + 32]);
                var semi = name.IndexOf(';');
                if (semi >= 0) name = name[..semi];
                if (string.Equals(name, path[depth], StringComparison.OrdinalIgnoreCase))
                {
                    lba = BitConverter.ToUInt32(dir, at + 2);
                    size = BitConverter.ToUInt32(dir, at + 10);
                    found = true;
                    break;
                }
                at += len;
            }
            if (!found) return null;
        }
        return size == 0 || size > 32 * 1024 * 1024 ? null : Read(lba, size);
    }

    public void Dispose() => _fs.Dispose();
}
