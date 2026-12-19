using System.Runtime.InteropServices;
using System.Text.Json;
using Corvus.Api.Models.Systems;

namespace Corvus.Api.Tests;

public sealed class ManagedFilesTests
{
    [Theory]
    [InlineData("/etc")]
    [InlineData("nested/..")]
    [InlineData("a//b")]
    [InlineData(".")]
    [InlineData("a\\b")]
    [InlineData("dir/")]
    public void InvalidPathsRejected(string path)
    {
        Assert.False(new FileCommand("list", path).Valid());
        Assert.False(new FileCommand("mkdir", "", path).Valid());
        Assert.False(new FileCommand("rename", "", "abc", path, "a-1").Valid());
    }

    [Fact]
    public void ConflictsAndDataLimitsApplyToBothPeers()
    {
        Assert.False(new FileCommand("save", "", "a", Data: [1]).Valid());
        Assert.False(new FileCommand("upload", "", "a", Data: new byte[262145]).Valid());
        Assert.False(new FileCommand("save", "", "a", Revision: "abc", Data: [0xff]).Valid());
        Assert.False(new FileCommand("save", "", "a", Revision: "abc", Data: [0]).Valid());
        var cmd = new FileCommand("upload", "dir", "test.bin", Data: [0xff, 0, 42]);
        Assert.True(cmd.Valid());
        var wire = JsonSerializer.Serialize(cmd, FileWire.Default.FileCommand);
        var copy = JsonSerializer.Deserialize(wire, Corvus.Agent.Models.FileWire.Default.FileCommand);
        Assert.Equal(cmd.Data, copy!.Data);
        Assert.False(ManagedFiles.Rpc(new("files.manage", FileContent: wire), default).Success);
    }

    [Fact]
    public void PinnedRootBlocksLinksOverwritesStaleVersionsAndRecursiveRemoval()
    {
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64)) return;
        var sandbox = Directory.CreateTempSubdirectory("corvus-files-");
        try
        {
            string root = sandbox.FullName;
            ManagedPage Invoke(FileCommand command) => ManagedFiles.Execute(root, command, default);
            ManagedEntry Get(string name) => Invoke(new("list", "")).Entries.Single(e => e.Name == name);
            Invoke(new("mkdir", "", "folder"));
            Invoke(new("upload", "folder", "inside", Data: [0]));
            Assert.Throws<IOException>(() => Invoke(new("delete", "", "folder", Revision: Get("folder").Revision)));
            Directory.CreateSymbolicLink(Path.Combine(root, "link"), Path.Combine(root, "folder"));
            Assert.Throws<IOException>(() => Invoke(new("list", "link")));
            File.CreateSymbolicLink(Path.Combine(root, "file-link"), Path.Combine(root, "folder/inside"));
            Assert.DoesNotContain(Invoke(new("list", "")).Entries, x => x.Name.Contains("link"));
            Invoke(new("upload", "", "a", Data: [65]));
            var original = Get("a").Revision;
            Assert.Throws<IOException>(() => Invoke(new("upload", "", "a", Data: [66])));
            Invoke(new("save", "", "a", Revision: original, Data: [66]));
            Assert.Throws<IOException>(() => Invoke(new("save", "", "a", Revision: original, Data: [67])));
            Assert.Equal(new byte[] { 66 }, Invoke(new("read", "", "a", Revision: Get("a").Revision)).Data);
            Assert.Throws<IOException>(() => Invoke(new("rename", "", "a", "folder", Get("a").Revision)));
            Invoke(new("rename", "", "a", "b", Get("a").Revision));
            Invoke(new("delete", "", "b", Revision: Get("b").Revision));
            Assert.Single(Invoke(new("list", "")).Entries);
        }
        finally { sandbox.Delete(true); }
    }
}
