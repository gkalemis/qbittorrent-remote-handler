using System.Security.Cryptography;
using QBitRemoteHandler.Models;

namespace QBitRemoteHandler.Services;

public sealed record TorrentFileCleanup(string Path, byte[] Digest)
{
    public static TorrentFileCleanup? Capture(TorrentSource source)
    {
        if (source.IsMagnet) return null;
        if (!System.IO.Path.GetExtension(source.Value).Equals(".torrent", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only local .torrent files can be removed.");
        using var stream = File.OpenRead(source.Value);
        return new(source.Value, SHA256.HashData(stream));
    }

    public string? Complete(bool succeeded, bool remove)
    {
        if (!succeeded || !remove) return null;
        try
        {
            if (!File.Exists(Path)) return null;
            using (var stream = File.OpenRead(Path))
                if (!SHA256.HashData(stream).AsSpan().SequenceEqual(Digest))
                    return "The local .torrent file changed and was kept.";
            File.Delete(Path);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "The local .torrent file could not be deleted. You can remove it manually.";
        }
    }
}
