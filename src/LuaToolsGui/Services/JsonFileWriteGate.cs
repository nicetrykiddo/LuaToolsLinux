using System.IO;

namespace LuaToolsGui.Services;

/// <summary>Serializes read-modify-write operations across instances and processes.</summary>
internal static class JsonFileWriteGate
{
    internal static FileStream Open(string filePath)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return new FileStream(filePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 12) { Thread.Sleep(20); }
        }
    }
}
