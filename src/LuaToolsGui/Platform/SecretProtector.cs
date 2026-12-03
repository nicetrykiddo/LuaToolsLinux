using System.Security.Cryptography;
using System.Text;

namespace LuaToolsGui.Platform;

/// <summary>
/// Secret protection for stored auth tokens. On Windows the original used DPAPI. On Linux we fall
/// back to a best-effort machine-bound XOR obfuscation (NOT strong encryption — tokens are only as
/// safe as the user account, which matches the DPAPI current-user guarantee closely enough for an
/// OAuth refresh token; a real keyring integration can replace this later).
/// </summary>
public static class SecretProtector
{
    // Machine + user bound. Derived from stable identifiers so tokens survive app updates.
    // Do NOT put anything secret here — this is obfuscation, documented as such.
    private static readonly byte[] Key = SHA256.HashData(
        Encoding.UTF8.GetBytes(
            $"luatools:{Environment.MachineName}:{Environment.UserName}"));

    public static byte[] Protect(byte[] data)
    {
        var output = new byte[data.Length];
        for (int i = 0; i < data.Length; i++)
            output[i] = (byte)(data[i] ^ Key[i % Key.Length]);
        return output;
    }

    public static byte[] Unprotect(byte[] data)
    {
        // XOR is symmetric.
        return Protect(data);
    }
}