using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using QBitRemoteHandler.Models;

namespace QBitRemoteHandler.Services;

public sealed class QBittorrentClient : IDisposable
{
    private readonly HttpClient client;
    private readonly Uri baseUri;

    public QBittorrentClient(AppConfig config)
    {
        baseUri = ConfigStore.ValidateServerUrl(config.ServerUrl);
        client = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer() })
        {
            BaseAddress = baseUri,
            Timeout = TimeSpan.FromSeconds(15)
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

    public async Task<string[]> GetTagsAsync()
    {
        using var response = await client.GetAsync("api/v2/torrents/tags");
        EnsureSuccess(response, "tags");
        return await response.Content.ReadFromJsonAsync<string[]>() ?? [];
    }

    public async Task AddAsync(TorrentSource source, string category, string savePath,
        string tags, bool startPaused)
    {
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

        using var response = await client.PostAsync("api/v2/torrents/add", form);
        EnsureSuccess(response, "torrent submission");
    }

    private static void EnsureSuccess(HttpResponseMessage response, string operation)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"qBittorrent {operation} failed (HTTP {(int)response.StatusCode}).");
    }

    public void Dispose() => client.Dispose();
}
