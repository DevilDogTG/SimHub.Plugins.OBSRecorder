using System;
using System.IO;
using System.Linq;
using DevDogs.ObsRecorder.Core.Updates;
using AwesomeAssertions;
using Xunit;
using static DevDogs.ObsRecorder.Core.Tests.Updates.UpdateTestData;

namespace DevDogs.ObsRecorder.Core.Tests.Updates;

public class PluginFileSwapTests
{
    private const long Stamp = 638_000_000_000_000_000;

    [Fact]
    public void Install_ReplacesEveryFileAndKeepsTheOldOnesRenamed()
    {
        using var folder = PluginFolder();

        PluginFileSwap.Install(folder.Path, UpdatePackage.Read(ReleaseZip()), Stamp);

        foreach (var name in UpdatePackage.AllowedFiles)
        {
            folder.Read(name).Should().Be("new " + name);
            folder.Read($"{name}.{Stamp}.update-old").Should().Be("old " + name);
        }

        folder.Names().Should().NotContain(n => n.EndsWith(".update-new", StringComparison.Ordinal));
    }

    [Fact]
    public void Install_FileNotThereBefore_IsAdded()
    {
        using var folder = PluginFolder();
        File.Delete(Path.Combine(folder.Path, "DevDogs.ObsRecorder.INSTALL.txt"));

        PluginFileSwap.Install(folder.Path, UpdatePackage.Read(ReleaseZip()), Stamp);

        folder.Read("DevDogs.ObsRecorder.INSTALL.txt").Should().Be("new DevDogs.ObsRecorder.INSTALL.txt");
        folder.Names().Should().NotContain($"DevDogs.ObsRecorder.INSTALL.txt.{Stamp}.update-old");
    }

    [Fact]
    public void Install_FolderWithoutThePlugin_ThrowsAndWritesNothing()
    {
        using var folder = new TempFolder();

        var install = () => PluginFileSwap.Install(folder.Path, UpdatePackage.Read(ReleaseZip()), Stamp);

        install.Should().Throw<UpdateException>().WithMessage("the plugin's files are not in *");
        folder.Names().Should().BeEmpty();
    }

    [Fact]
    public void Install_FailureWhileSwapping_PutsTheFolderBack()
    {
        using var folder = PluginFolder();
        var before = folder.Names();
        // A folder where the Core DLL's old copy should go makes its rename fail after the plugin DLL was swapped.
        var blocker = $"{UpdatePackage.CoreDll}.{Stamp}.update-old";
        Directory.CreateDirectory(Path.Combine(folder.Path, blocker));
        var files = UpdatePackage.Read(Zip(UpdatePackage.PluginDll, UpdatePackage.CoreDll));

        var install = () => PluginFileSwap.Install(folder.Path, files, Stamp);

        install.Should().Throw<UpdateException>().WithMessage("could not write to *");
        folder.Names().Should().BeEquivalentTo(before.Append(blocker));
        foreach (var name in UpdatePackage.AllowedFiles)
        {
            folder.Read(name).Should().Be("old " + name);
        }
    }

    [Fact]
    public void Install_FailureWhileWriting_LeavesNoNewFiles()
    {
        using var folder = PluginFolder();
        var before = folder.Names();
        var blocker = $"{UpdatePackage.CoreDll}.{Stamp}.update-new";
        Directory.CreateDirectory(Path.Combine(folder.Path, blocker));

        var install = () => PluginFileSwap.Install(folder.Path, UpdatePackage.Read(ReleaseZip()), Stamp);

        install.Should().Throw<UpdateException>();
        folder.Names().Should().BeEquivalentTo(before.Append(blocker));
        folder.Read(UpdatePackage.PluginDll).Should().Be("old " + UpdatePackage.PluginDll);
    }

    [Fact]
    public void RemoveLeftovers_DeletesOnlyThisPluginsUpdateFiles()
    {
        using var folder = PluginFolder();
        string[] leftovers =
        [
            $"DevDogs.ObsRecorder.dll.{Stamp}.update-old",
            $"DevDogs.ObsRecorder.Core.dll.{Stamp}.update-old",
            $"DevDogs.ObsRecorder.CHANGELOG.md.{Stamp}.update-new",
        ];
        string[] kept =
        [
            $"DevDogs.ObsRecorder.Other.dll.{Stamp}.update-old",
            "DevDogs.ObsRecorder.dll.abc.update-old",
            "DevDogs.ObsRecorder.dll.old",
        ];
        foreach (var name in leftovers.Concat(kept))
        {
            File.WriteAllText(Path.Combine(folder.Path, name), "x");
        }

        var removed = PluginFileSwap.RemoveLeftovers(folder.Path);

        removed.Should().Be(leftovers.Length);
        folder.Names().Should().BeEquivalentTo(UpdatePackage.AllowedFiles.Concat(kept));
    }
}
