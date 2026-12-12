using LuaToolsGui.Services;
using Xunit;

namespace LuaToolsGui.Tests;

public sealed class SteamLaunchTests
{
    [Fact]
    public void NativeLaunchUsesSlssteamWithoutExternalInstaller()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string userRoot = Path.Combine(root.FullName, ".local", "share", "SLSsteam");
            string wrapper = CreateFile(Path.Combine(userRoot, "path", "steam"));
            string module = CreateFile(Path.Combine(userRoot, "SLSsteam.so"));

            var installation = Assert.IsType<NativeSlsInstallation>(
                NativeSlsInstallation.Find(root.FullName, Path.Combine(root.FullName, "usr")));

            Assert.False(installation.IsPackaged);
            Assert.Equal(module, installation.ModulePath);
            var launch = installation.BuildLaunchInfo();
            Assert.Equal(wrapper, launch.FileName);
            Assert.Equal(new[] { "-cef-enable-debugging" }, launch.ArgumentList);
            Assert.False(launch.UseShellExecute);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void UpstreamArchPackageTakesPriorityOverHomeWrapper()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string userRoot = Path.Combine(root.FullName, ".local", "share", "SLSsteam");
            CreateFile(Path.Combine(userRoot, "path", "steam"));
            CreateFile(Path.Combine(userRoot, "SLSsteam.so"));
            string system = Path.Combine(root.FullName, "usr");
            string entry = CreateFile(Path.Combine(system, "share", "applications", "SLSsteam.desktop"));
            string module = CreateFile(Path.Combine(system, "lib", "libSLSsteam.so"));

            var installation = Assert.IsType<NativeSlsInstallation>(NativeSlsInstallation.Find(root.FullName, system));

            Assert.True(installation.IsPackaged);
            Assert.Equal(module, installation.ModulePath);
            var launch = installation.BuildLaunchInfo();
            Assert.Equal("/usr/bin/gio", launch.FileName);
            Assert.Equal(new[] { "launch", entry }, launch.ArgumentList);
            Assert.False(launch.UseShellExecute);
            Assert.True(launch.CreateNoWindow);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void DoesNotCombineUnrelatedPackageAndHomeFiles()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string system = Path.Combine(root.FullName, "usr");
            CreateFile(Path.Combine(root.FullName, ".local", "share", "SLSsteam", "path", "steam"));
            CreateFile(Path.Combine(system, "lib", "libSLSsteam.so"));

            Assert.Null(NativeSlsInstallation.Find(root.FullName, system));
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void DoesNotLaunchHomeLayoutLeftByManagedMoon()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            string userRoot = Path.Combine(root.FullName, ".local", "share", "SLSsteam");
            CreateFile(Path.Combine(userRoot, "path", "steam"));
            string module = CreateFile(Path.Combine(userRoot, "SLSsteam.so"));
            CreateFile(Path.Combine(userRoot, "pattern-refresh"));

            Assert.Null(NativeSlsInstallation.Find(root.FullName, Path.Combine(root.FullName, "usr")));
            Assert.Equal("fixture", File.ReadAllText(module));
        }
        finally { root.Delete(recursive: true); }
    }

    private static string CreateFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "fixture");
        return path;
    }
}
