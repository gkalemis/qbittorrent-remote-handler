# qBittorrent Remote Handler

A Windows application that opens an **Add to qBittorrent** dialog for magnet
links and `.torrent` files, then submits them to a remote qBittorrent WebUI.
Choose a category, tags, save path and start state before adding a torrent.

## Requirements and build

Build on Windows with the **.NET 10 SDK**. The published self-contained x64
executable includes its runtime; the destination PC does not need an SDK.

Run these commands in PowerShell from the repository directory:

```powershell
dotnet restore
dotnet build
dotnet run --project tests/RegressionTests.csproj
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=embedded -o publish
```

The result is `publish\QBitRemoteHandler.exe`. Native runtime libraries are
bundled and extracted locally by .NET when required at startup.

## Configure and test

Run the executable without arguments to open settings:

```powershell
.\publish\QBitRemoteHandler.exe
```

Enter your qBittorrent WebUI address and credentials **inside the application**.
Use a save path visible to the remote server or container, such as
`/downloads/uncategorized`. Click **Test connection**, then **Save**.

Open a torrent from PowerShell, replacing the example filename:

```powershell
.\publish\QBitRemoteHandler.exe "$env:USERPROFILE\Downloads\example.torrent"
```

In Command Prompt, use this syntax instead:

```cmd
publish\QBitRemoteHandler.exe "%USERPROFILE%\Downloads\example.torrent"
```

Check that categories load, choose the desired settings, and press **Add**.
Verify the result in the remote WebUI. **Cancel** does not submit anything.
The connection-test button currently checks HTTP success only; loading
categories and successfully submitting a torrent provide a stronger check.

## Local torrent-file cleanup

For local `.torrent` files, **Delete .torrent file after successful add** starts
checked each time. Uncheck it to keep that one file; the choice is not saved.
The checkbox is omitted for magnet links. Only the source `.torrent` file is
deleted, never the downloaded content. Deletion is permanent.

Server requests allow up to 120 seconds so a server with sleeping disks has time
to respond. The Add dialog displays **Waiting for server...** while submitting.
After a submission timeout, connection loss, server error, or unrecognized
successful response, the handler checks the torrent hash with read-only queries:
two-second intervals, ten seconds per query and a sixty-second
overall confirmation limit. Transient lookup failures are retried within that
limit. The add request is never resent automatically.

If confirmation remains inconclusive, the app keeps the local file and asks you
to check the WebUI before retrying. Closing the dialog stops waiting and keeps
the file; it cannot undo a request the server has already received.

A file is removed only after a confirmed add or an approved, successful tracker
refresh. Cancelling, declining a refresh, or a failed operation keeps the file.
If the file changes during submission or deletion fails, the app reports that
it was kept without retrying the successful server operation.

## Duplicate torrents and start state

- **Add paused** starts unchecked for every dialog. Checking it affects only
  that submission; the choice is not saved, and old saved values are ignored.
- **Size** shows the total payload size for v1, v2 and hybrid torrents.
  Magnet links show **Unknown** unless they include an exact length (`xl`).
- **Free space** checks the remote save path when the dialog opens and
  when the path changes. **Server overview** means qBittorrent returned a
  general disk reading that may differ from the selected destination.
  If no reading is available, the dialog shows **Unknown**. The check
  runs in the background and does not prevent adding a torrent.
- Selecting a category displays its remote save path and disables manual path
  editing. With no category, the configured default path is editable.
- Category submissions use Automatic Torrent Management; uncategorized
  submissions use Manual Torrent Management.
- Duplicate detection compares torrent hashes across **all categories**, not
  filenames. It supports v1, v2 and hybrid torrents, plus hex/base32 v1 magnets
  and SHA-256 v2 magnets.
- If the torrent exists, the dialog shows its name and current category and
  asks whether to **refresh trackers only**. **No** makes no changes.
- **Yes** adds missing trackers from the incoming file/link and requests a
  reannounce. Existing trackers, category, save path, tags and paused/running
  state are preserved. Reannounce timing remains controlled by qBittorrent.
- If submission returns HTTP 409, the application checks for a duplicate again.
  If no match can be confirmed, it reports the conflict instead of treating it
  as a duplicate.

## Register with Windows, Waterfox or Firefox

Keep the published executable at a stable location, then run:

```powershell
.\publish\QBitRemoteHandler.exe --register
```

Registration applies only to the current Windows user and requires no
administrator privileges. It adds this application as a candidate handler;
selecting a default is a separate step. Existing defaults and other handlers,
including Transmission Remote GUI, are not removed.

In Waterfox, open **Settings > Downloads** and locate **Applications** or
**Files and applications**. You can also search settings for `applications`.
For each torrent content type, choose **Use other...** and select the published
executable. Some sites use `application/x-bittorrent`; others produce an
`unknown/unknown` torrent entry, so configure both if present.

Configure `magnet` separately in the applications list, or select the executable
when a magnet link prompts you to choose an application. Firefox has similar
application handling settings; their location varies by version. Windows
Default Apps can also select handlers for `.torrent` and `magnet`.

To remove this application's registration:

```powershell
.\publish\QBitRemoteHandler.exe --unregister
```

## Configuration and privacy

- Real server addresses, usernames, passwords, private tracker URLs and machine
  paths are not included in the source. Built-in examples are placeholders.
- Runtime configuration is stored only under the current user's
  `%APPDATA%\qBittorrent Remote Handler\config.json`.
- The password is encrypted with Windows DPAPI using the current user scope.
  Other configuration fields are plain JSON. Do not share this file or copy it
  into the repository; DPAPI data is tied to the Windows user environment.
- Server URLs accept HTTP or HTTPS and reject embedded credentials. Use HTTPS
  over untrusted networks. HTTP sends credentials and requests unencrypted.
- Inputs are restricted to magnet links and `.torrent` files up to 20 MiB.
- API status errors omit response bodies and credentials.
- Build output, runtime configuration and `PROJECT_SESSION_SUMMARY.md` are
  ignored by Git. Regression fixtures use synthetic data and `.example` hosts.

## Validation and limitations

Built and published on Windows using .NET SDK 10.0.400. Manual testing confirmed
connection, torrent submission, Waterfox file handling, duplicate tracker
refresh and the unchecked paused default. Automated regression checks cover
metadata parsing, hash matching, tracker requests, conflicts and paused state
without contacting a real server.

The add request uses qBittorrent's `stopped` parameter. Older server versions
that require `paused` have not been validated. Registration and configuration
are explicit local actions; building the project does not perform them.

## License

MIT. See [LICENSE](LICENSE).
