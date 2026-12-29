using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class ProtocolQueueTests
{
    [Fact]
    public void OversizeUtf8LinkCannotEscapeQueueLimit()
    {
        string root = Directory.CreateTempSubdirectory("luatools-protocol-").FullName;
        try
        {
            ProtocolService.WritePending("luatools://install/123?x=" + new string('猫', 3000), root);
            Assert.Null(ProtocolService.TryReadPending(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void ConcurrentLinksAreDeliveredIndividually()
    {
        string root = Directory.CreateTempSubdirectory("luatools-protocol-").FullName;
        try
        {
            var links = Enumerable.Range(1, 25).Select(n => $"luatools://install/{n}").ToArray();
            Parallel.ForEach(links, url => ProtocolService.WritePending(url, root));
            var received = new List<string>();
            string? url;
            while ((url = ProtocolService.TryReadPending(root)) is not null)
                received.Add(url);
            Assert.Equal(links.Length, received.Count);
            Assert.Equal(links.Order(), received.Order());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void LegacyPendingFileIsStillDelivered()
    {
        string root = Directory.CreateTempSubdirectory("luatools-protocol-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "protocol_url.tmp"), "luatools://manage/123");
            ProtocolService.WritePending("luatools://manage/456", root);
            Assert.Equal("luatools://manage/123", ProtocolService.TryReadPending(root));
            Assert.Equal("luatools://manage/456", ProtocolService.TryReadPending(root));
            Assert.Null(ProtocolService.TryReadPending(root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void InvalidSchemeIsNotQueuedAndSilentFlagSurvives()
    {
        string root = Directory.CreateTempSubdirectory("luatools-protocol-").FullName;
        try
        {
            ProtocolService.WritePending("https://example.com/123", root);
            Assert.Null(ProtocolService.TryReadPending(root));
            ProtocolService.WritePending("luatools://install/silent/123", root);
            var (action, appId, silent) = ProtocolService.Parse(ProtocolService.TryReadPending(root)!);
            Assert.Equal("install", action);
            Assert.Equal(123, appId);
            Assert.True(silent);
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
