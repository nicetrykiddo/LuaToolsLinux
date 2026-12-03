using System.IO.Compression;
using LuaToolsGui.Services.Downloads;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class ManifestPayloadTests
{
    [Fact]
    public void ZipBytesAreRecognizedEvenWhenProviderNamesFileLua()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".lua");
        try
        {
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(archive.CreateEntry("2406770.lua").Open());
                writer.Write("addappid(2406770)");
            }
            Assert.True(ManifestJobFactory.IsZip(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void BareLuaIsNotTreatedAsZipBecauseOfFilename()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
        try
        {
            File.WriteAllText(path, "addappid(2406770)");
            Assert.False(ManifestJobFactory.IsZip(path));
        }
        finally { File.Delete(path); }
    }
}
