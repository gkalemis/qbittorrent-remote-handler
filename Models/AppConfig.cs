namespace QBitRemoteHandler.Models;

public sealed class AppConfig
{
    public string ServerUrl { get; set; } = "http://server-address:8081";
    public string Username { get; set; } = "";
    public string EncryptedPassword { get; set; } = "";
    public string DefaultCategory { get; set; } = "";
    public string DefaultSavePath { get; set; } = "/downloads/uncategorized";
    public string[] DefaultTags { get; set; } = [];
    public bool StartPaused { get; set; }
    public bool RememberLastCategory { get; set; } = true;
}

public sealed record TorrentSource(string Value, bool IsMagnet)
{
    public static TorrentSource Parse(string input)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > 32768)
            throw new ArgumentException("The torrent request is empty or too long.");

        if (Uri.TryCreate(input, UriKind.Absolute, out var uri) &&
            uri.Scheme.Equals("magnet", StringComparison.OrdinalIgnoreCase))
            return new(input, true);

        var fullPath = Path.GetFullPath(input);
        if (!Path.GetExtension(fullPath).Equals(".torrent", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only magnet links and .torrent files are supported.");
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The selected .torrent file does not exist.");
        if (new FileInfo(fullPath).Length > 20 * 1024 * 1024)
            throw new ArgumentException("The .torrent file exceeds the 20 MiB safety limit.");
        return new(fullPath, false);
    }
}
