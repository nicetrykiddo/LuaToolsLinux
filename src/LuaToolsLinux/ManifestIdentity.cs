using System.Buffers.Binary;

namespace LuaToolsLinux;

internal static class ManifestIdentity
{
    public static bool Matches(string file, string name)
    {
        var parts = Path.GetFileNameWithoutExtension(name).Split('_');
        if (parts.Length != 2 || !SteamLibrary.IsAppId(parts[0]) ||
            !ulong.TryParse(parts[1], out ulong expectedManifest)) return false;
        return Read(file) is { } id &&
            id.DepotId == ulong.Parse(parts[0]) && id.ManifestId == expectedManifest;
    }

    internal static (ulong DepotId, ulong ManifestId)? Read(string file)
    {
        const uint metadataMagic = 0x1F4812BE;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length < 16 || stream.Length > 512L * 1024 * 1024) return null;
            Span<byte> header = stackalloc byte[8];
            while (stream.Position + 8 <= stream.Length)
            {
                stream.ReadExactly(header);
                uint magic = BinaryPrimitives.ReadUInt32LittleEndian(header);
                uint count = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
                if (count > stream.Length - stream.Position) return null;
                if (magic != metadataMagic)
                {
                    stream.Seek(count, SeekOrigin.Current);
                    continue;
                }
                if (count > 256 * 1024) return null;
                byte[] body = new byte[count];
                stream.ReadExactly(body);
                ulong depot = 0, manifest = 0;
                int i = 0;
                while (i < body.Length)
                {
                    if (!Varint(body, ref i, out var tag)) return null;
                    int field = (int)(tag >> 3), wire = (int)(tag & 7);
                    if (wire == 0)
                    {
                        if (!Varint(body, ref i, out var value)) return null;
                        if (field == 1) depot = value;
                        if (field == 2) manifest = value;
                    }
                    else if (wire == 1) i += 8;
                    else if (wire == 5) i += 4;
                    else if (wire == 2)
                    {
                        if (!Varint(body, ref i, out var size) || size > int.MaxValue) return null;
                        i += (int)size;
                    }
                    else return null;
                    if (i > body.Length) return null;
                }
                return depot > 0 && manifest > 0 ? (depot, manifest) : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException or ArgumentException)
        {
            return null;
        }
        return null;
    }

    private static bool Varint(byte[] data, ref int i, out ulong value)
    {
        value = 0;
        for (int n = 0; n < 10 && i < data.Length; n++)
        {
            byte b = data[i++];
            if (n == 9 && b > 1) return false;
            value |= (ulong)(b & 0x7f) << (n * 7);
            if ((b & 0x80) == 0) return true;
        }
        return false;
    }
}
