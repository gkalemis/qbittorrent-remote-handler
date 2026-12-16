using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QBitRemoteHandler.Models;
using QBitRemoteHandler.Services;
using QBitRemoteHandler.UI;

internal static class Tests
{
    private static int passed;
    [STAThread]
    private static void Main()
    {
        CleanupTests();
        MetadataTests();
        SynchronizationContext.SetSynchronizationContext(null);
        ApiTests().GetAwaiter().GetResult();
        SleepingServerTests().GetAwaiter().GetResult();
        var config = JsonSerializer.Deserialize<AppConfig>("{\"StartPaused\":true}")!;
        using var form = new AddTorrentForm(new TorrentSource("magnet:?xt=urn:btih:" + new string('a', 40), true), config, new ConfigStore());
        var paused = Descendants(form).OfType<CheckBox>().Single(c => c.Text == "Add paused");
        Check(!paused.Checked, "legacy saved paused value is ignored");
        Check(!JsonSerializer.Serialize(config).Contains("StartPaused"), "paused state is not serialized");
        Console.WriteLine($"Passed {passed} regression checks.");
    }
    private static void CleanupTests()
    {
        var file = Path.Combine(Path.GetTempPath(), "cleanup-" + Guid.NewGuid() + ".torrent");
        try
        {
            File.WriteAllText(file, "synthetic fixture");
            var source = new TorrentSource(file, false);
            var cleanup = TorrentFileCleanup.Capture(source)!;
            cleanup.Complete(false, true);
            Check(File.Exists(file), "failed or cancelled operation keeps file");
            cleanup.Complete(true, false);
            Check(File.Exists(file), "unchecked cleanup keeps file");
            File.WriteAllText(file, "changed fixture");
            Check(cleanup.Complete(true, true) is not null && File.Exists(file), "changed file is preserved");
            cleanup = TorrentFileCleanup.Capture(source)!;
            using (var locked = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                Check(cleanup.Complete(true, true) is not null, "locked file yields cleanup warning");
            Check(File.Exists(file), "locked file remains");
            Check(cleanup.Complete(true, true) is null && !File.Exists(file), "successful cleanup deletes only source file");
            Check(cleanup.Complete(true, true) is null, "already removed file is harmless");
            Check(TorrentFileCleanup.Capture(new("magnet:?xt=urn:btih:" + new string('a', 40), true)) is null, "magnets have no file cleanup");
            using var first = new AddTorrentForm(source, new(), new());
            var checkbox = Descendants(first).OfType<CheckBox>().Single(c => c.Text.StartsWith("Delete .torrent"));
            Check(checkbox.Checked, "cleanup starts checked");
            checkbox.Checked = false;
            using var second = new AddTorrentForm(source, new(), new());
            Check(Descendants(second).OfType<CheckBox>().Single(c => c.Text.StartsWith("Delete .torrent")).Checked, "cleanup choice is not remembered");
            using var magnetForm = new AddTorrentForm(new("magnet:?xt=urn:btih:" + new string('a', 40), true), new(), new());
            Check(!Descendants(magnetForm).OfType<CheckBox>().Any(c => c.Text.StartsWith("Delete .torrent")), "magnet dialog omits cleanup control");
        }
        finally { if (File.Exists(file)) File.Delete(file); }
    }

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (var item in Descendants(child)) yield return item;
        }
    }
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAILED: " + name);
        passed++;
    }
    private static void MetadataTests()
    {
        var directory = Path.Combine(Path.GetTempPath(), "qbit-tests-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var file = Path.Combine(directory, "fixture.torrent");
            var info = "d6:lengthi1e4:name1:x12:piece lengthi16384e6:pieces20:12345678901234567890e";
            string tracker = "https://tracker.example/announce";
            File.WriteAllText(file, "d8:announce" + tracker.Length + ":" + tracker + "4:info" + info + "e", Encoding.ASCII);
            var metadata = TorrentMetadata.Read(TorrentSource.Parse(file));
            var hash = Convert.ToHexString(SHA1.HashData(Encoding.ASCII.GetBytes(info))).ToLowerInvariant();
            Check(metadata.Hashes.SequenceEqual(new[] { hash }), "v1 original info bytes hashed");
            Check(metadata.Trackers.SequenceEqual(new[] { tracker }), "announce extracted");
            var magnet = TorrentMetadata.Read(new("magnet:?xt=urn:btih:" + hash.ToUpperInvariant() + "&tr=" + Uri.EscapeDataString(tracker), true));
            Check(magnet.Hashes.SequenceEqual(metadata.Hashes), "file and hex magnet share identity");
            Check(magnet.Trackers.SequenceEqual(metadata.Trackers), "magnet tracker decoded");
            var base32 = TorrentMetadata.Read(new("magnet:?xt=urn:btih:" + new string('A', 32), true));
            Check(base32.Hashes.Single() == new string('0', 40), "base32 magnet decoded");
            Check(metadata.TotalBytes == 1 && magnet.TotalBytes is null, "single file and unknown magnet size");
            using var preview = new AddTorrentForm(new("magnet:?xt=urn:btih:" + hash + "&xl=1073741824", true), new(), new());
            Check(Descendants(preview).Any(c => c.Text == "1 GiB"), "magnet size shown before login");
            File.WriteAllText(file, "d4:infod5:filesld6:lengthi5eed6:lengthi8eed4:attr1:p6:lengthi3eeeee");
            Check(TorrentMetadata.Read(new(file, false)).TotalBytes == 13, "sum files excluding padding");
            File.WriteAllText(file, "d4:infod9:file treed1:ad1:bd0:d6:lengthi42eeeee12:meta versioni2eee");
            Check(TorrentMetadata.Read(new(file, false)).TotalBytes == 42, "nested v2 file size");
            var v2info = "d9:file treede12:meta versioni2e4:name1:xe";
            File.WriteAllText(file, "d4:info" + v2info + "e", Encoding.ASCII);
            var v2 = TorrentMetadata.Read(new(file, false));
            var v2hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(v2info))).ToLowerInvariant();
            Check(v2.Hashes.SequenceEqual(new[] { v2hash }), "v2 SHA256 identity");
            Check(TorrentMetadata.Read(new("magnet:?xt=urn:btmh:1220" + v2hash, true)).Hashes.Single() == v2hash, "v2 magnet identity");
            var hybridInfo = "d12:meta versioni2e6:pieces0:e";
            File.WriteAllText(file, "d4:info" + hybridInfo + "e", Encoding.ASCII);
            Check(TorrentMetadata.Read(new(file, false)).Hashes.Length == 2, "hybrid has both identities");
            foreach (var invalid in new[] { "", "d4:info", "d4:info99999999:xe", "d4:infode4:infodee", "d4:infodeejunk", new string('l', 70) })
            {
                File.WriteAllText(file, invalid);
                bool rejected = false;
                try { TorrentMetadata.Read(new(file, false)); } catch (ArgumentException) { rejected = true; }
                Check(rejected, "malformed metadata rejected");
            }
        }
        finally { Directory.Delete(directory, true); }
    }
    private static async Task ApiTests()
    {
        string hash = new('a', 40);
        var metadata = new TorrentMetadata([hash], ["https://tracker.example/old", "https://tracker.example/new"]);
        using var disk = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" },
            new FakeHandler(request => Task.FromResult(Json(request.RequestUri!.PathAndQuery switch
            {
                "/api/v2/app/defaultSavePath" => "/files/a & b",
                "/api/v2/app/getFreeSpaceAtPath?path=%2Ffiles%2Fa%20%26%20b" => "4294967296",
                "/api/v2/app/getFreeSpaceAtPath?path=%2Ffull" => "0",
                "/api/v2/sync/maindata?rid=0" => """{"server_state":{"free_space_on_disk":123}}""",
                _ => "-1"
            }))));
        Check(await disk.GetFreeSpaceAsync("", default) == (4294967296L, true), "default folder and encoded path");
        Check(await disk.GetFreeSpaceAsync("/full", default) == (0L, true), "zero space is valid");
        Check(await disk.GetFreeSpaceAsync("/other", default) == (123L, false), "general reading is marked separately");
        var requests = new List<(string Path, string Body)>();
        using var client = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" }, new FakeHandler(async request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
            requests.Add((path, body));
            return Json(path switch
            {
                "/api/v2/torrents/info?filter=all" => "[{\"hash\":\"" + hash + "\",\"name\":\"Existing\",\"category\":\"Different category\"}]",
                var p when p.StartsWith("/api/v2/torrents/trackers?") => "[{\"url\":\"https://tracker.example/old\"}]",
                _ => ""
            });
        }));
        var existing = await client.FindExistingAsync(metadata);
        Check(existing?.Category == "Different category", "duplicate found across categories");
        await client.RefreshTrackersAsync(existing!, metadata);
        var update = requests.Single(r => r.Path.EndsWith("/addTrackers"));
        Check(Uri.UnescapeDataString(update.Body).Contains("https://tracker.example/new") && !update.Body.Contains("old"), "only missing tracker added");
        Check(requests.Last() == ("/api/v2/torrents/reannounce", "hashes=" + hash), "reannounce targets existing hash");
        Check(requests.Count == 4 && requests.All(r => !r.Path.EndsWith("/add") && !r.Body.Contains("category=") && !r.Body.Contains("stopped=")), "refresh sends no torrent or state changes");
        using var empty = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" }, new FakeHandler(_ => Task.FromResult(Json("[]"))));
        Check(await empty.FindExistingAsync(metadata) is null, "new torrent has no duplicate");
        string v2 = new('b', 64);
        using var truncated = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" }, new FakeHandler(_ => Task.FromResult(Json("[{\"hash\":\"" + v2[..40] + "\"}]"))));
        Check(await truncated.FindExistingAsync(new([v2], [])) is not null, "v2 truncated server ID matches");
        using var conflict = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" }, new FakeHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict))));
        bool caught = false;
        try { await conflict.AddAsync(new("magnet:?xt=urn:btih:" + hash, true), "", "", "", false); }
        catch (TorrentConflictException) { caught = true; }
        Check(caught, "409 stays distinguishable from other failures");
        foreach (var body in new[] { "Fails.", "", "Ok." })
        {
            using var reply = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" }, new FakeHandler(request => Task.FromResult(Json(request.Method == HttpMethod.Post ? body : "[]"))));
            bool success = true;
            try { await reply.AddAsync(new("magnet:?xt=urn:btih:" + hash, true), "", "", "", false); }
            catch (InvalidOperationException) { success = false; }
            Check(success == (body == "Ok."), "submission requires explicit success acknowledgement");
        }
        foreach (var body in new[] { "", "accepted" })
        {
            int posts = 0, reads = 0;
            using var delayed = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" }, new FakeHandler(request =>
            {
                if (request.Method == HttpMethod.Post) { posts++; return Task.FromResult(Json(body)); }
                reads++;
                return Task.FromResult(Json(reads < 2 ? "[]" : "[{\"hash\":\"" + hash + "\"}]"));
            }));
            await delayed.AddAsync(new("magnet:?xt=urn:btih:" + hash, true), "", "", "", false);
            Check(posts == 1 && reads == 2, "delayed hash confirmation succeeds without resubmitting");
        }

    }
    private static async Task SleepingServerTests()
    {
        string hash = new('c', 40);
        foreach (var failure in new[] { "timeout", "network", "gateway" })
        {
            int posts = 0, reads = 0;
            var messages = new List<string>();
            using var client = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" }, new FakeHandler(request =>
            {
                if (request.Method == HttpMethod.Post)
                {
                    posts++;
                    if (failure == "timeout") throw new TaskCanceledException("Simulated timeout");
                    if (failure == "network") throw new HttpRequestException("Simulated connection loss");
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.GatewayTimeout));
                }
                if (++reads == 1) throw new HttpRequestException("Still waking up");
                return Task.FromResult(Json("[{\"hash\":\"" + hash + "\"}]"));
            }));
            await client.AddAsync(new("magnet:?xt=urn:btih:" + hash, true), "", "", "", false, messages.Add);
            Check(posts == 1 && reads == 2, "uncertain submission confirms without duplicate POST: " + failure);
            Check(messages.Count == 2 && messages.All(m => m.StartsWith("Waiting for server")), "waiting and confirmation progress reported");
        }
        int cancelledReads = 0;
        using var cancellation = new CancellationTokenSource();
        using var cancelledClient = new QBittorrentClient(new AppConfig { ServerUrl = "https://server.example/" }, new FakeHandler(request =>
        {
            if (request.Method == HttpMethod.Post) { cancellation.Cancel(); throw new TaskCanceledException(); }
            cancelledReads++;
            return Task.FromResult(Json("[]"));
        }));
        bool cancelled = false;
        try { await cancelledClient.AddAsync(new("magnet:?xt=urn:btih:" + hash, true), "", "", "", false, cancellationToken: cancellation.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        Check(cancelled && cancelledReads == 0, "closing cancels waiting rather than starting confirmation");
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    private sealed class FakeHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => send(request);
    }
}
