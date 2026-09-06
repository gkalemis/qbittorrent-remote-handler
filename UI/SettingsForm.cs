using QBitRemoteHandler.Models;
using QBitRemoteHandler.Services;

namespace QBitRemoteHandler.UI;

public sealed class SettingsForm : Form
{
    private readonly AppConfig config;
    private readonly ConfigStore store;
    private readonly TextBox server = new() { Width = 330 };
    private readonly TextBox username = new() { Width = 330 };
    private readonly TextBox password = new() { Width = 330, UseSystemPasswordChar = true };
    private readonly TextBox defaultPath = new() { Width = 330 };

    public SettingsForm(AppConfig config, ConfigStore store)
    {
        this.config = config;
        this.store = store;
        Text = "qBittorrent Remote Handler Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        MinimizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        server.Text = config.ServerUrl;
        username.Text = config.Username;
        defaultPath.Text = config.DefaultSavePath;
        password.PlaceholderText = string.IsNullOrEmpty(config.EncryptedPassword)
            ? "Required" : "Leave blank to keep current password";

        var test = new Button { Text = "Test connection", AutoSize = true };
        var save = new Button { Text = "Save", AutoSize = true };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel, CausesValidation = false };
        cancel.Click += (_, _) => Close();
        test.Click += async (_, _) => await TestAsync();
        save.Click += (_, _) => SaveSettings();

        var layout = new TableLayoutPanel { Padding = new Padding(12), AutoSize = true, ColumnCount = 2 };
        layout.Controls.Add(new Label { Text = "Server URL", AutoSize = true }, 0, 0);
        layout.Controls.Add(server, 1, 0);
        layout.Controls.Add(new Label { Text = "Username", AutoSize = true }, 0, 1);
        layout.Controls.Add(username, 1, 1);
        layout.Controls.Add(new Label { Text = "Password", AutoSize = true }, 0, 2);
        layout.Controls.Add(password, 1, 2);
        layout.Controls.Add(new Label { Text = "Default save path", AutoSize = true }, 0, 3);
        layout.Controls.Add(defaultPath, 1, 3);
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight };
        buttons.Controls.AddRange([test, save, cancel]);
        layout.Controls.Add(buttons, 1, 4);
        Controls.Add(layout);
        AcceptButton = save;
        CancelButton = cancel;
    }

    private string EffectivePassword()
    {
        if (!string.IsNullOrEmpty(password.Text)) return password.Text;
        if (!string.IsNullOrEmpty(config.EncryptedPassword)) return ConfigStore.Unprotect(config.EncryptedPassword);
        throw new InvalidOperationException("Enter a password.");
    }

    private async Task TestAsync()
    {
        try
        {
            using var client = new QBittorrentClient(new AppConfig { ServerUrl = server.Text });
            await client.LoginAsync(username.Text.Trim(), EffectivePassword());
            MessageBox.Show(this, "Connection successful.", "qBittorrent", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex) { ShowSafeError(ex); }
    }

    private void SaveSettings()
    {
        try
        {
            ConfigStore.ValidateServerUrl(server.Text);
            if (string.IsNullOrWhiteSpace(username.Text)) throw new InvalidOperationException("Username is required.");
            config.ServerUrl = server.Text.Trim();
            config.Username = username.Text.Trim();
            config.DefaultSavePath = string.IsNullOrWhiteSpace(defaultPath.Text)
                ? "/downloads/uncategorized" : defaultPath.Text.Trim();
            if (!string.IsNullOrEmpty(password.Text)) config.EncryptedPassword = ConfigStore.Protect(password.Text);
            if (string.IsNullOrEmpty(config.EncryptedPassword)) throw new InvalidOperationException("Password is required.");
            store.Save(config);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex) { ShowSafeError(ex); }
    }

    private void ShowSafeError(Exception ex) => MessageBox.Show(this, ex.Message,
        "Unable to save settings", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
