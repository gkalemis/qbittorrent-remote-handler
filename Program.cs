using QBitRemoteHandler.Models;
using QBitRemoteHandler.Services;
using QBitRemoteHandler.UI;

namespace QBitRemoteHandler;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            if (args.Length == 1 && args[0].Equals("--register", StringComparison.OrdinalIgnoreCase))
            {
                ProtocolRegistrar.Register(Application.ExecutablePath);
                MessageBox.Show("Handler registered. Select it in Firefox or Windows Default Apps.");
                return;
            }
            if (args.Length == 1 && args[0].Equals("--unregister", StringComparison.OrdinalIgnoreCase))
            {
                ProtocolRegistrar.Unregister();
                MessageBox.Show("Handler registration removed.");
                return;
            }

            var store = new ConfigStore();
            var config = store.Load();
            if (!File.Exists(store.FilePath) || args.Length == 0)
            {
                using var settings = new SettingsForm(config, store);
                if (settings.ShowDialog() != DialogResult.OK || args.Length == 0) return;
            }
            if (args.Length != 1) throw new ArgumentException("Open one magnet link or .torrent file at a time.");
            using var form = new AddTorrentForm(TorrentSource.Parse(args[0]), config, store);
            Application.Run(form);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "qBittorrent Remote Handler", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
