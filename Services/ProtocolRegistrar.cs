using Microsoft.Win32;

namespace QBitRemoteHandler.Services;

public static class ProtocolRegistrar
{
    private const string MagnetProgId = "QBitRemoteHandler.Magnet";
    private const string TorrentProgId = "QBitRemoteHandler.Torrent";
    private const string ApplicationKey = @"Software\QBitRemoteHandler";
    private const string RegisteredName = "qBittorrent Remote Handler";

    public static void Register(string executable)
    {
        var command = $"\"{executable}\" \"%1\"";
        using (var magnet = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{MagnetProgId}"))
        {
            magnet.SetValue(null, "URL:Magnet Link");
            magnet.SetValue("URL Protocol", "");
            magnet.CreateSubKey(@"shell\open\command")!.SetValue(null, command);
        }
        using (var torrent = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{TorrentProgId}"))
        {
            torrent.SetValue(null, "Torrent file");
            torrent.CreateSubKey(@"shell\open\command")!.SetValue(null, command);
        }
        using var extension = Registry.CurrentUser.CreateSubKey(@"Software\Classes\.torrent\OpenWithProgids");
        extension.SetValue(TorrentProgId, Array.Empty<byte>(), RegistryValueKind.None);
        using var capabilities = Registry.CurrentUser.CreateSubKey($@"{ApplicationKey}\Capabilities");
        capabilities.SetValue("ApplicationName", RegisteredName);
        capabilities.CreateSubKey("UrlAssociations")!.SetValue("magnet", MagnetProgId);
        capabilities.CreateSubKey("FileAssociations")!.SetValue(".torrent", TorrentProgId);
        using var registered = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications");
        registered.SetValue(RegisteredName, $@"{ApplicationKey}\Capabilities");
    }

    public static void Unregister()
    {
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{MagnetProgId}", false);
        Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{TorrentProgId}", false);
        Registry.CurrentUser.DeleteSubKeyTree(ApplicationKey, false);
        using (var registered = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
            registered?.DeleteValue(RegisteredName, false);
        using var extension = Registry.CurrentUser.OpenSubKey(@"Software\Classes\.torrent\OpenWithProgids", true);
        extension?.DeleteValue(TorrentProgId, false);
    }
}
