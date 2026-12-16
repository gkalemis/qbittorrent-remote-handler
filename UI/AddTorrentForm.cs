using QBitRemoteHandler.Models;
using QBitRemoteHandler.Services;

namespace QBitRemoteHandler.UI;

public sealed class AddTorrentForm : Form
{
    private readonly TorrentSource source;
    private readonly AppConfig config;
    private readonly ConfigStore store;
    private QBittorrentClient? client;
    private readonly CancellationTokenSource lifetime = new();
    private readonly Label freeSpace = new() { AutoSize = true, Text = "Checking..." };
    private CancellationTokenSource? spaceRequest;
    private readonly Label status = new() { AutoSize = true, MaximumSize = new Size(420, 0) };
    private readonly ComboBox category = new() { Width = 300, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox savePath = new() { Width = 300 };
    private readonly TextBox tags = new() { Width = 300 };
    private readonly CheckBox paused = new() { Text = "Add paused", AutoSize = true };
    private readonly CheckBox removeFile = new() { Text = "Delete .torrent file after successful add", AutoSize = true, Checked = true };
    private TorrentFileCleanup? cleanup;
    private readonly Button add = new() { Text = "Add", AutoSize = true, Enabled = false };
    private Dictionary<string, string> categories = new();

    public AddTorrentForm(TorrentSource source, AppConfig config, ConfigStore store)
    {
        this.source = source;
        this.config = config;
        this.store = store;
        Text = "Add to qBittorrent";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        savePath.Text = config.DefaultSavePath;
        tags.Text = string.Join(", ", config.DefaultTags);
        paused.Checked = false;
        category.SelectedIndexChanged += (_, _) => UpdatePathState();
        add.Click += async (_, _) => await AddAsync();
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel, CausesValidation = false };
        cancel.Click += (_, _) => Close();
        var settings = new Button { Text = "Settings", AutoSize = true };
        settings.Click += (_, _) => { using var form = new SettingsForm(config, store); form.ShowDialog(this); };

        var sourceText = new TextBox { Width = 420, ReadOnly = true, Text = DisplaySource() };
        var layout = new TableLayoutPanel { Padding = new Padding(12), AutoSize = true, ColumnCount = 2 };
        layout.Controls.Add(new Label { Text = "Torrent", AutoSize = true }, 0, 0); layout.Controls.Add(sourceText, 1, 0);
        layout.Controls.Add(new Label { Text = "Size", AutoSize = true }, 0, 1);
        layout.Controls.Add(new Label { Text = DisplaySize(), AutoSize = true }, 1, 1);
        layout.Controls.Add(new Label { Text = "Free space", AutoSize = true }, 0, 2);
        layout.Controls.Add(freeSpace, 1, 2);
        layout.Controls.Add(new Label { Text = "Category", AutoSize = true }, 0, 3); layout.Controls.Add(category, 1, 3);
        layout.Controls.Add(new Label { Text = "Save path", AutoSize = true }, 0, 4); layout.Controls.Add(savePath, 1, 4);
        layout.Controls.Add(new Label { Text = "Tags", AutoSize = true }, 0, 5); layout.Controls.Add(tags, 1, 5);
        layout.Controls.Add(paused, 1, 6);
        if (!source.IsMagnet) layout.Controls.Add(removeFile, 1, 7);
        var buttons = new FlowLayoutPanel { AutoSize = true };
        buttons.Controls.AddRange([settings, add, cancel]); layout.Controls.Add(buttons, 1, source.IsMagnet ? 7 : 8);
        layout.Controls.Add(status, 1, source.IsMagnet ? 8 : 9);
        Controls.Add(layout);
        AcceptButton = add;
        CancelButton = cancel;
        Shown += async (_, _) => await LoadRemoteDataAsync();
    }

    private string DisplaySize()
    {
        try
        {
            if (TorrentMetadata.Read(source).TotalBytes is not long bytes) return "Unknown";
            return FormatBytes(bytes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or FormatException)
        {
            return "Unknown";
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB"];
        double size = bytes;
        int unit = 0;
        while (size >= 1024) { size /= 1024; unit++; }
        return $"{size:0.##} {units[unit]}";
    }

    private async Task RefreshSpaceAsync()
    {
        if (client is null || lifetime.IsCancellationRequested) return;
        spaceRequest?.Cancel();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        spaceRequest = request;
        freeSpace.Text = "Checking...";
        try
        {
            await Task.Delay(350, request.Token);
            var result = await client.GetFreeSpaceAsync(savePath.Text, request.Token);
            if (!request.IsCancellationRequested)
                freeSpace.Text = result is { } space
                    ? FormatBytes(space.Bytes) + (space.ExactPath ? "" : " (server overview)")
                    : "Unknown";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or IOException or FormatException)
        {
            if (!request.IsCancellationRequested) freeSpace.Text = "Unknown";
        }
        finally
        {
            if (spaceRequest == request) spaceRequest = null;
        }
    }

    private string DisplaySource()
    {
        if (!source.IsMagnet) return Path.GetFileName(source.Value);
        var match = System.Text.RegularExpressions.Regex.Match(source.Value, "[?&]dn=([^&]+)");
        return match.Success ? Uri.UnescapeDataString(match.Groups[1].Value.Replace('+', ' ')) : "Magnet link";
    }

    private async Task LoadRemoteDataAsync()
    {
        try
        {
            client = new QBittorrentClient(config);
            await client.LoginAsync(config.Username, ConfigStore.Unprotect(config.EncryptedPassword));
            categories = await client.GetCategoriesAsync();
            var availableTags = await client.GetTagsAsync();
            category.Items.Add("(No category)");
            foreach (var name in categories.Keys.OrderBy(x => x)) category.Items.Add(name);
            var wanted = config.RememberLastCategory ? config.DefaultCategory : "";
            category.SelectedItem = categories.ContainsKey(wanted) ? wanted : "(No category)";
            if (availableTags.Length > 0 && tags.Text.Length == 0) tags.PlaceholderText = string.Join(", ", availableTags);
            add.Enabled = true;
            savePath.TextChanged += async (_, _) => await RefreshSpaceAsync();
            await RefreshSpaceAsync();
        }
        catch (Exception ex) { if (!IsDisposed) MessageBox.Show(this, ex.Message, "Connection failed", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private void UpdatePathState()
    {
        var selected = category.SelectedItem?.ToString() ?? "";
        string? path = null;
        var categorized = selected != "(No category)" && categories.TryGetValue(selected, out path);
        if (categorized) savePath.Text = path!;
        else if (!savePath.Enabled) savePath.Text = config.DefaultSavePath;
        savePath.Enabled = !categorized;
    }

    private async Task AddAsync()
    {
        if (client is null) return;
        try
        {
            add.Enabled = false;
            status.Text = "Waiting for server... checking for an existing torrent.";
            var selected = category.SelectedItem?.ToString() ?? "";
            if (selected == "(No category)") selected = "";
            cleanup = TorrentFileCleanup.Capture(source);
            var metadata = TorrentMetadata.Read(source);
            var existing = await client.FindExistingAsync(metadata, lifetime.Token);
            if (IsDisposed) return;
            if (existing is not null)
            {
                await OfferTrackerRefreshAsync(existing, metadata);
                return;
            }
            try
            {
                await client.AddAsync(source, selected, savePath.Text, tags.Text, paused.Checked,
                    message => { if (!IsDisposed) status.Text = message; }, lifetime.Token);
            }
            catch (TorrentConflictException)
            {
                // Another client may have added it after our initial check.
                existing = await client.FindExistingAsync(metadata, lifetime.Token);
                if (IsDisposed) return;
                if (existing is null) throw;
                await OfferTrackerRefreshAsync(existing, metadata);
                return;
            }
            if (IsDisposed) return;
            if (config.RememberLastCategory) config.DefaultCategory = selected;
            try { store.Save(config); }
            catch (Exception)
            {
                MessageBox.Show(this, "Torrent added successfully, but preferences could not be saved.",
                    "Preferences not saved", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            FinishSuccessfulOperation("Torrent added successfully.");
        }
        catch (Exception ex)
        {
            if (IsDisposed || lifetime.IsCancellationRequested) return;
            MessageBox.Show(this, ex.Message,
                ex is SubmissionUnconfirmedException ? "Submission not confirmed" : "Unable to add torrent",
                MessageBoxButtons.OK, ex is SubmissionUnconfirmedException ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
        }
        finally { if (!IsDisposed) { add.Enabled = true; status.Text = ""; } }
    }

    private async Task OfferTrackerRefreshAsync(ExistingTorrent existing, TorrentMetadata metadata)
    {
        var currentCategory = string.IsNullOrEmpty(existing.Category) ? "(No category)" : existing.Category;
        var answer = MessageBox.Show(this,
            $"This torrent already exists:\n{existing.Name}\nCategory: {currentCategory}\n\nRefresh trackers only?\nAny new trackers will be added and a reannounce requested.\nCategory, save path, and paused/running state will stay unchanged.",
            "Torrent already exists", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes) return;
        await client!.RefreshTrackersAsync(existing, metadata);
        if (IsDisposed) return;
        MessageBox.Show(this, "Trackers updated and reannounce requested.", "Trackers refreshed",
            MessageBoxButtons.OK, MessageBoxIcon.Information);
        FinishSuccessfulOperation("Trackers refreshed successfully.");
    }

    private void FinishSuccessfulOperation(string successMessage)
    {
        if (IsDisposed) return;
        var warning = cleanup?.Complete(succeeded: true, remove: removeFile.Checked);
        if (warning is not null)
            MessageBox.Show(this, successMessage + "\n\n" + warning, "Local file kept",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        DialogResult = DialogResult.OK;
        Close();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { lifetime.Cancel(); client?.Dispose(); }
        base.Dispose(disposing);
    }
}
