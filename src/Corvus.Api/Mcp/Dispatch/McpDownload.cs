using System.Text.Json.Nodes;

namespace Corvus.Api.Mcp;

// Keep database snapshots off the managed heap. Only the initiating connection
// may read chunks while the job is retained; never expose a server path.
internal sealed class McpDownload : IDisposable
{
    private FileStream? file;
    private readonly object gate = new();

    internal FileStream Create()
    {
        var options = new FileStreamOptions {
            Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        lock (gate)
            return file = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
    }

    internal McpResult Read(long offset)
    {
        lock (gate)
        {
            if (file == null || offset < 0 || offset >= file.Length) return McpResult.Error("invalid_offset");
            var block = new byte[Math.Min(49152,file.Length-offset)];
            file.Position = offset;
            file.ReadExactly(block);
            return new(new JsonObject { ["offset"]=offset, ["totalBytes"]=file.Length,
                ["base64"]=Convert.ToBase64String(block), ["done"]=file.Position == file.Length });
        }
    }

    public void Dispose()
    {
        lock (gate) { file?.Dispose(); file = null; }
    }
}
