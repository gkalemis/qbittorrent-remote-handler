using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QBitRemoteHandler.Models;

namespace QBitRemoteHandler.Services;

public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    public string DirectoryPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "qBittorrent Remote Handler");
    public string FilePath => Path.Combine(DirectoryPath, "config.json");

    public AppConfig Load() => File.Exists(FilePath)
        ? JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), JsonOptions) ?? new()
        : new();

    public void Save(AppConfig config)
    {
        ValidateServerUrl(config.ServerUrl);
        Directory.CreateDirectory(DirectoryPath);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(config, JsonOptions), new UTF8Encoding(false));
        File.Move(temporary, FilePath, true);
    }

    public static string Protect(string password) => Convert.ToBase64String(
        ProtectedData.Protect(Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser));

    public static string Unprotect(string encrypted) => Encoding.UTF8.GetString(
        ProtectedData.Unprotect(Convert.FromBase64String(encrypted), null, DataProtectionScope.CurrentUser));

    public static Uri ValidateServerUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(uri.UserInfo))
            throw new ArgumentException("Server URL must be an HTTP(S) address without embedded credentials.");
        return new Uri(uri.ToString().TrimEnd('/') + "/");
    }
}
