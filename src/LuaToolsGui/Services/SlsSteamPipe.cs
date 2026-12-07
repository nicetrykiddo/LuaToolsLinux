using System.Runtime.InteropServices;
using System.Text;

namespace LuaToolsGui.Services;

internal static class SlsSteamPipe
{
    internal const string DefaultPath = "/tmp/SLSsteam.API";
    private const int WriteOnly = 1;
    private const int NonBlocking = 0x800;
    private const int NoFollow = 0x20000;
    private const int CloseOnExec = 0x80000;
    private const int TypeMask = 0xF000;
    private const int RegularFile = 0x8000;
    private const int NamedPipe = 0x1000;

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open(string path, int flags);

    [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static extern int Stat(int fd, IntPtr buffer);

    [DllImport("libc", EntryPoint = "write", SetLastError = true)]
    private static extern nint Write(int fd, byte[] bytes, nuint count);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int Close(int fd);

    [DllImport("libc", EntryPoint = "ftruncate", SetLastError = true)]
    private static extern int TruncateFile(int fd, long length);

    [DllImport("libc", EntryPoint = "lseek", SetLastError = true)]
    private static extern long SeekFile(int fd, long offset, int whence);

    internal static string CompatibilityCommand(long appId, string? tool = null)
    {
        ValidateAppId(appId);
        if (tool is null) return $"getcompat|{appId}";
        if (tool.Length == 0 || tool.Any(character =>
            !char.IsAsciiLetterOrDigit(character) && character is not '_' and not '-' and not '.'))
            throw new ArgumentException("Invalid compatibility tool name.", nameof(tool));
        return $"setcompat|{appId}|{tool}";
    }

    internal static void Send(string command, string? path = null)
    {
        if (!OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("SLSsteam commands require Linux.");
        if (string.IsNullOrWhiteSpace(command) || command.Any(c => c is '\r' or '\n') ||
            command.Length > 512 || !command.All(c => c <= 127 && c >= 32))
            throw new ArgumentException("Invalid SLSsteam command.", nameof(command));

        path ??= DefaultPath;
        // SLSsteam accepts both FIFO and regular-file commands. FIFO writes are atomic
        // at this size, but concurrent truncate+write on the regular file can silently
        // drop an install command. Serialize all LuaTools writers across processes.
        using var gate = new Mutex(false, "LuaToolsGui.SlsSteamApiWriter");
        bool locked;
        try { locked = gate.WaitOne(TimeSpan.FromSeconds(3)); }
        catch (AbandonedMutexException) { locked = true; }
        if (!locked)
            throw new IOException("SLSsteam API is busy. Try again after the current command.");
        try
        {
        int fd = Open(path, WriteOnly | NonBlocking | NoFollow | CloseOnExec);
        if (fd < 0)
            throw new IOException($"Cannot open the SLSsteam API at {path} (errno {Marshal.GetLastPInvokeError()}). Enable API: yes and restart Steam.");

        try
        {
            IntPtr stat = Marshal.AllocHGlobal(512);
            try
            {
                for (int i = 0; i < 512; i++) Marshal.WriteByte(stat, i, 0);
                if (Stat(fd, stat) != 0)
                    throw new IOException("Cannot inspect the SLSsteam API endpoint.");
                int modeOffset = RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.X64 => 24,
                    Architecture.Arm64 => 16,
                    _ => throw new PlatformNotSupportedException("Unsupported SLSsteam API architecture.")
                };
                int type = Marshal.ReadInt32(stat, modeOffset) & TypeMask;
                if (type is not RegularFile and not NamedPipe)
                    throw new IOException("The SLSsteam API endpoint is not a regular file or FIFO.");
                if (type == RegularFile)
                {
                    if (TruncateFile(fd, 0) != 0 || SeekFile(fd, 0, 0) != 0)
                        throw new IOException("Could not reset the SLSsteam API command file.");
                }
            }
            finally { Marshal.FreeHGlobal(stat); }

            byte[] bytes = Encoding.ASCII.GetBytes(command + "\n");
            nint written = Write(fd, bytes, (nuint)bytes.Length);
            if (written != bytes.Length)
                throw new IOException($"Could not write the SLSsteam command (errno {Marshal.GetLastPInvokeError()}).");
        }
        finally { Close(fd); }
        }
        finally { gate.ReleaseMutex(); }
    }

    private static void ValidateAppId(long appId)
    {
        if (appId is <= 0 or > uint.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(appId));
    }
}
