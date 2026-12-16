using System.Security.Cryptography;
using System.Text;
using QBitRemoteHandler.Models;

namespace QBitRemoteHandler.Services;

public sealed record TorrentMetadata(string[] Hashes, string[] Trackers, long? TotalBytes = null)
{
    public static TorrentMetadata Read(TorrentSource source)
    {
        if (source.IsMagnet) return ReadMagnet(source.Value);
        using var stream = File.OpenRead(source.Value);
        if (stream.Length > 20 * 1024 * 1024) throw new ArgumentException("The .torrent file exceeds the 20 MiB safety limit.");
        var data = new byte[(int)stream.Length];
        stream.ReadExactly(data);
        var reader = new BencodeReader(data);
        var root = reader.Read() as Dictionary<string, object>;
        if (root is null || reader.Position != data.Length || reader.InfoStart < 0 ||
            !root.TryGetValue("info", out var value) || value is not Dictionary<string, object> info)
            throw new ArgumentException("The .torrent file contains invalid metadata.");
        var bytes = data.AsSpan(reader.InfoStart, reader.InfoLength);
        var hashes = new List<string>();
        bool v2 = info.TryGetValue("meta version", out var version) && version is long n && n == 2;
        if (!v2 || info.ContainsKey("pieces")) hashes.Add(Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant());
        if (v2) hashes.Add(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        var trackers = new List<string>();
        if (root.TryGetValue("announce", out var announce) && announce is byte[] url) trackers.Add(Encoding.UTF8.GetString(url));
        if (root.TryGetValue("announce-list", out var tiers) && tiers is List<object> list)
            foreach (var tier in list.OfType<List<object>>())
                foreach (var tracker in tier.OfType<byte[]>()) trackers.Add(Encoding.UTF8.GetString(tracker));
        return new(hashes.ToArray(), CleanTrackers(trackers), ReadSize(info));
    }

    private static long? ReadSize(Dictionary<string, object> info)
    {
        if (info.GetValueOrDefault("file tree") is Dictionary<string, object> tree)
            return SumFiles(tree.Values, true);
        if (info.GetValueOrDefault("files") is List<object> files)
            return SumFiles(files, false);
        return FileSize(info);
    }

    private static long? FileSize(Dictionary<string, object> file)
    {
        if (file.GetValueOrDefault("attr") is byte[] attr && attr.Contains((byte)'p')) return 0;
        return file.GetValueOrDefault("length") is long length && length >= 0 ? length : null;
    }

    private static long? SumFiles(IEnumerable<object> entries, bool tree)
    {
        long? total = null;
        foreach (var entry in entries)
        {
            if (entry is not Dictionary<string, object> node) return null;
            var size = !tree ? FileSize(node) :
                node.GetValueOrDefault("") is Dictionary<string, object> leaf ? FileSize(leaf) : SumFiles(node.Values, true);
            if (size is null || size > long.MaxValue - (total ?? 0)) return null;
            total = (total ?? 0) + size;
        }
        return total;
    }

    private static TorrentMetadata ReadMagnet(string value)
    {
        var hashes = new List<string>();
        var trackers = new List<string>();
        long? size = null;
        foreach (var part in new Uri(value).Query.TrimStart('?').Split('&'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length != 2) continue;
            var key = Uri.UnescapeDataString(pair[0]);
            var text = Uri.UnescapeDataString(pair[1].Replace('+', ' '));
            if (key.Equals("xl", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var length))
                size = length;
            if (key.Equals("tr", StringComparison.OrdinalIgnoreCase)) trackers.Add(text);
            if (!key.Equals("xt", StringComparison.OrdinalIgnoreCase)) continue;
            if (text.StartsWith("urn:btih:", StringComparison.OrdinalIgnoreCase))
            {
                var hash = text[9..];
                if (hash.Length == 32) hash = DecodeBase32(hash);
                if (hash.Length == 40 && hash.All(Uri.IsHexDigit)) hashes.Add(hash.ToLowerInvariant());
            }
            if (text.StartsWith("urn:btmh:1220", StringComparison.OrdinalIgnoreCase))
            {
                var hash = text[13..];
                if (hash.Length == 64 && hash.All(Uri.IsHexDigit)) hashes.Add(hash.ToLowerInvariant());
            }
        }
        if (hashes.Count == 0) throw new ArgumentException("The magnet link has no supported torrent hash.");
        return new(hashes.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(), CleanTrackers(trackers), size);
    }

    private static string DecodeBase32(string text)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var result = new List<byte>();
        int bits = 0, buffer = 0;
        foreach (char c in text.ToUpperInvariant())
        {
            int digit = alphabet.IndexOf(c);
            if (digit < 0) return "";
            buffer = (buffer << 5) | digit;
            bits += 5;
            if (bits >= 8) { bits -= 8; result.Add((byte)(buffer >> bits)); }
        }
        return Convert.ToHexString(result.ToArray());
    }

    private static string[] CleanTrackers(IEnumerable<string> values) => values
        .Where(s => !s.Any(char.IsControl) && Uri.TryCreate(s, UriKind.Absolute, out var uri) &&
            uri.Scheme is "http" or "https" or "udp" or "ws" or "wss")
        .Distinct(StringComparer.Ordinal).ToArray();

    // Hash the original info bytes: re-encoding would change the torrent's identity.
    private sealed class BencodeReader(byte[] data)
    {
        public int Position { get; private set; }
        public int InfoStart { get; private set; } = -1;
        public int InfoLength { get; private set; }
        private int nodes;
        public object Read(int depth = 0)
        {
            if (depth > 64 || ++nodes > 1000000 || Position >= data.Length) throw Invalid();
            byte token = data[Position];
            if (token >= '0' && token <= '9') return ReadBytes();
            Position++;
            if (token == 'i')
            {
                int start = Position;
                while (Position < data.Length && data[Position] != 'e') Position++;
                if (Position == data.Length || !long.TryParse(Encoding.ASCII.GetString(data, start, Position - start),
                    System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out long number)) throw Invalid();
                Position++;
                return number;
            }
            if (token == 'l')
            {
                var list = new List<object>();
                while (Position < data.Length && data[Position] != 'e') list.Add(Read(depth + 1));
                End();
                return list;
            }
            if (token == 'd')
            {
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                while (Position < data.Length && data[Position] != 'e')
                {
                    string key = Encoding.Latin1.GetString(ReadBytes());
                    int start = Position;
                    var item = Read(depth + 1);
                    if (!dict.TryAdd(key, item)) throw Invalid();
                    if (depth == 0 && key == "info") { InfoStart = start; InfoLength = Position - start; }
                }
                End();
                return dict;
            }
            throw Invalid();
        }
        private byte[] ReadBytes()
        {
            int length = 0, digits = 0;
            while (Position < data.Length && data[Position] >= '0' && data[Position] <= '9')
            {
                if (++digits > 8) throw Invalid();
                length = length * 10 + data[Position++] - '0';
            }
            if (digits == 0 || Position >= data.Length || data[Position++] != ':' || length > data.Length - Position) throw Invalid();
            var value = data.AsSpan(Position, length).ToArray();
            Position += length;
            return value;
        }
        private void End() { if (Position >= data.Length || data[Position++] != 'e') throw Invalid(); }
        private static ArgumentException Invalid() => new("The .torrent file contains invalid metadata.");
    }
}
