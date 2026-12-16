using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using QBitRemoteHandler.Models;

namespace QBitRemoteHandler.Services;

public sealed class QBittorrentClient : IDisposable
{
    private readonly HttpClient client;
    private readonly Uri baseUri;

    public QBittorrentClient(AppConfig config, HttpMessageHandler? handler = null)
    {
        baseUri = ConfigStore.ValidateServerUrl(config.ServerUrl);
        client = new HttpClient(handler ?? new HttpClientHandler { CookieContainer = new CookieContainer() })
        {
            BaseAddress = baseUri,
            Timeout = TimeSpan.FromSeconds(120)
        };
        client.DefaultRequestHeaders.Referrer = baseUri;
    }

    public async Task LoginAsync(string username, string password)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = username,
            ["password"] = password
        });
        using var response = await client.PostAsync("api/v2/auth/login", content);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("qBittorrent authentication failed.");
    }

    public async Task<Dictionary<string, string>> GetCategoriesAsync()
    {
        using var response = await client.GetAsync("api/v2/torrents/categories");
        EnsureSuccess(response, "categories");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.EnumerateObject().ToDictionary(
            p => p.Name,
            p => p.Value.TryGetProperty("savePath", out var path) ? path.GetString() ?? "" : "");
    }

    public async Task<(long Bytes, bool ExactPath)?> GetFreeSpaceAsync(string path, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(path))
            path = (await client.GetStringAsync("api/v2/app/defaultSavePath", token)).Trim();

        if (Path.IsPathFullyQualified(path) || path.StartsWith('/'))
        {
            using var response = await client.GetAsync("api/v2/app/getFreeSpaceAtPath?path=" + Uri.EscapeDataString(path), token);
            if (response.IsSuccessStatusCode &&
                long.TryParse(await response.Content.ReadAsStringAsync(token), out var bytes) && bytes >= 0)
                return (bytes, true);
        }

        // Older servers only expose the Web UI's general disk reading.
        using var data = await client.GetFromJsonAsync<JsonDocument>("api/v2/sync/maindata?rid=0", token);
        if (data?.RootElement.ValueKind == JsonValueKind.Object &&
            data.RootElement.TryGetProperty("server_state", out var state) && state.ValueKind == JsonValueKind.Object &&
            state.TryGetProperty("free_space_on_disk", out var free) && free.ValueKind == JsonValueKind.Number &&
            free.TryGetInt64(out var value) && value >= 0)
            return (value, false);
        return null;
    }

    public async Task<string[]> GetTagsAsync()
    {
        using var response = await client.GetAsync("api/v2/torrents/tags");
        EnsureSuccess(response, "tags");
        return await response.Content.ReadFromJsonAsync<string[]>() ?? [];
    }

    public async Task<ExistingTorrent?> FindExistingAsync(TorrentMetadata metadata, CancellationToken cancellationToken = default)
    {
        // Deliberately omit category filters: identity is global across the server.
        using var response = await client.GetAsync("api/v2/torrents/info?filter=all", cancellationToken);
        EnsureSuccess(response, "duplicate check");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        foreach (var torrent in json.RootElement.EnumerateArray())
        {
            string Get(string name) => torrent.TryGetProperty(name, out var item) ? item.GetString() ?? "" : "";
            var id = Get("hash");
            if (metadata.Hashes.Any(hash =>
                hash.Equals(id, StringComparison.OrdinalIgnoreCase) ||
                hash.Equals(Get("infohash_v1"), StringComparison.OrdinalIgnoreCase) ||
                hash.Equals(Get("infohash_v2"), StringComparison.OrdinalIgnoreCase) ||
                (hash.Length == 64 && hash[..40].Equals(id, StringComparison.OrdinalIgnoreCase))))
                return new ExistingTorrent(id, Get("name"), Get("category"));
        }
        return null;
    }

    public async Task RefreshTrackersAsync(ExistingTorrent torrent, TorrentMetadata metadata)
    {
        using var response = await client.GetAsync("api/v2/torrents/trackers?hash=" + Uri.EscapeDataString(torrent.Hash));
        EnsureSuccess(response, "tracker lookup");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var known = json.RootElement.EnumerateArray()
            .Select(t => t.GetProperty("url").GetString() ?? "").ToHashSet(StringComparer.Ordinal);
        var missing = metadata.Trackers.Where(t => !known.Contains(t)).ToArray();
        if (missing.Length > 0)
        {
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["hash"] = torrent.Hash, ["urls"] = string.Join("\n", missing)
            });
            using var added = await client.PostAsync("api/v2/torrents/addTrackers", content);
            EnsureSuccess(added, "tracker update");
        }
        using var announceContent = new FormUrlEncodedContent(new Dictionary<string, string> { ["hashes"] = torrent.Hash });
        using var announced = await client.PostAsync("api/v2/torrents/reannounce", announceContent);
        EnsureSuccess(announced, "tracker reannounce");
    }

    public async Task AddAsync(TorrentSource source, string category, string savePath,
        string tags, bool startPaused, Action<string>? reportStatus = null, CancellationToken cancellationToken = default)
    {
        var metadata = TorrentMetadata.Read(source);
        using var form = new MultipartFormDataContent();
        if (source.IsMagnet)
            form.Add(new StringContent(source.Value), "urls");
        else
        {
            var stream = File.OpenRead(source.Value);
            var file = new StreamContent(stream);
            form.Add(file, "torrents", Path.GetFileName(source.Value));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            form.Add(new StringContent(category), "category");
            form.Add(new StringContent("true"), "autoTMM");
        }
        else
        {
            form.Add(new StringContent(savePath.Trim()), "savepath");
            form.Add(new StringContent("false"), "autoTMM");
        }
        if (!string.IsNullOrWhiteSpace(tags)) form.Add(new StringContent(tags), "tags");
        form.Add(new StringContent(startPaused ? "true" : "false"), "stopped");

        reportStatus?.Invoke("Waiting for server... (up to 120 seconds)");
        try
        {
            using var response = await client.PostAsync("api/v2/torrents/add", form, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Conflict) throw new TorrentConflictException();
            // A gateway/server error may happen after the server accepted the torrent.
            if ((int)response.StatusCode < 500)
            {
                EnsureSuccess(response, "torrent submission");
                var acknowledgement = (await response.Content.ReadAsStringAsync(cancellationToken)).Trim();
                if (acknowledgement.Equals("Ok.", StringComparison.OrdinalIgnoreCase)) return;
                if (acknowledgement.Equals("Fails.", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("qBittorrent rejected the torrent. The local file has been kept.");
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            (ex is HttpRequestException or OperationCanceledException))
        {
            // The server may still finish processing after the connection times out.
        }
        cancellationToken.ThrowIfCancellationRequested();
        reportStatus?.Invoke("Waiting for server... checking whether the torrent was added.");
        await ConfirmSubmissionAsync(metadata, cancellationToken);
    }

    private async Task ConfirmSubmissionAsync(TorrentMetadata metadata, CancellationToken cancellationToken)
    {
        // Only GET requests are retried. Never resend an uncertain submission.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        for (int attempt = 0; !deadline.IsCancellationRequested; attempt++)
        {
            try
            {
                if (attempt > 0) await Task.Delay(2000, deadline.Token);
                using var queryTimeout = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
                queryTimeout.CancelAfter(TimeSpan.FromSeconds(10));
                if (await FindExistingAsync(metadata, queryTimeout.Token) is not null) return;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
            {
                // Retry transient lookup failures within the confirmation budget.
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        throw new SubmissionUnconfirmedException();
    }

    private static void EnsureSuccess(HttpResponseMessage response, string operation)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"qBittorrent {operation} failed (HTTP {(int)response.StatusCode}).");
    }

    public void Dispose() => client.Dispose();
}

public sealed record ExistingTorrent(string Hash, string Name, string Category);

public sealed class TorrentConflictException : InvalidOperationException
{
    public TorrentConflictException() : base("qBittorrent rejected the submission (HTTP 409). No matching existing torrent could be confirmed.") { }
}

public sealed class SubmissionUnconfirmedException : InvalidOperationException
{
    public SubmissionUnconfirmedException() : base("Could not confirm whether the torrent was added. Check the WebUI before retrying. The local .torrent file has been kept.") { }
}
