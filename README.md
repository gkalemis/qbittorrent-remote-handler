# qBittorrent Remote Handler

A small Windows application that opens an **Add to qBittorrent** dialog when a
browser sends it a magnet link or a `.torrent` file. It submits the selection to
a remote qBittorrent WebUI after the user chooses a category, tags and start
state.

## Security design

- No server address, username, password, tracker URL or host path is compiled
  into the application.
- The configuration is stored per user under
  `%APPDATA%\qBittorrent Remote Handler\config.json`.
- Passwords are encrypted with Windows DPAPI for the current Windows user.
- Server URLs are restricted to HTTP or HTTPS and cannot contain credentials.
- Inputs are restricted to magnet URIs and `.torrent` files of at most 20 MiB.
- API errors do not include credentials or response bodies.
- Protocol registration is per user and does not silently replace another
  application's current default.

Use HTTPS if the WebUI is accessed across an untrusted network. Plain HTTP is
appropriate only on a trusted private LAN.

## Build on Windows

Install the .NET 8 SDK, then run:

```powershell
dotnet restore
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -o publish
```

Run `publish\QBitRemoteHandler.exe` once to configure the server address and
credentials. Use a container-visible save path such as
`/downloads/uncategorized`, not a Windows filesystem path.

## Register with Windows and Firefox

Register the published executable for the current Windows user:

```powershell
.\publish\QBitRemoteHandler.exe --register
```

Then select **qBittorrent Remote Handler** for `magnet` links and `.torrent`
files in Windows Default Apps or Firefox. Registration does not require an
administrator account.

To remove the registration:

```powershell
.\publish\QBitRemoteHandler.exe --unregister
```

## Behaviour

- Selecting a qBittorrent category displays its remote save path and disables
  manual save-path editing.
- With no category, the configured default save path is editable.
- Category submissions enable Automatic Torrent Management; uncategorized
  submissions use Manual Torrent Management.
- The application submits only after the user presses **Add**.

## Development status

This initial version must be built and tested on Windows. Atlas does not have a
.NET SDK or a Windows GUI environment.
