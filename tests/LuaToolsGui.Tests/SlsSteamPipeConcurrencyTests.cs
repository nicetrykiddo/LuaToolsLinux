using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SlsSteamPipeConcurrencyTests
{
    [Fact]
    public void ConcurrentLocalWritersPreserveWholeCommands()
    {
        if (!OperatingSystem.IsLinux()) return;
        string dir = Directory.CreateTempSubdirectory("lt-pipe-writers-").FullName;
        string pipe = Path.Combine(dir, "command-api");
        try
        {
            File.WriteAllText(pipe, "");
            var commands = Enumerable.Range(1, 12).Select(i => $"getcompat|{100000+i}").ToArray();
            Parallel.ForEach(commands, command => SlsSteamPipe.Send(command, pipe));
            string final = File.ReadAllText(pipe);
            Assert.EndsWith("\n", final);
            Assert.Contains(final.TrimEnd(), commands);
            Assert.DoesNotContain('\0', final);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
