# Imnita Casting Playback Reporting

A server plugin for Jellyfin 12.4. The first milestone is to learn which requests distinguish Google Cast from native Moonfin playback. **This build only collects diagnostics.** It leaves the Devices widget, sessions, playback history and remote controls alone.

## Install the diagnostics preview

In Jellyfin 12.4, open **Dashboard → Plugins → Repositories**. Add **Imnita Casting Playback Reporting** using this URL.

```text
https://raw.githubusercontent.com/Shedlow/Imnita-Casting-Playback-Reporting/main/manifest.json
```

Save, open **Catalog**, select **Imnita Casting Playback Reporting**, install and restart Jellyfin. Open the plugin settings as an administrator. Recording is off by default. No captures are uploaded to GitHub. Keep test files out of public issues.

## Run a comparison

Use a quiet server. A test covers eligible video streams from all viewers.

1. Choose **On my phone or tablet**, select **Start test**, then play a video in Moonfin without casting.
2. Follow the prompts. Use Moonfin to control playback and the plugin to mark each action. You can finish early.
3. Select **Finish test** and **Download test file (.json)**. Save the file before clearing the results.
4. Clear results, choose **Google Cast to a TV or smart display** and repeat with the same video. Note the sender, receiver and app version separately.

No capture runs at startup. Events stay in memory for at most the capture limit plus ten minutes, with up to 2,048 events per capture. Clear removes the current trace. Exported copies remain wherever you save them. Treat them as private. The plugin stores keyed pseudonyms, relative timing, fixed action labels, range categories and coarse hints. It does not export raw headers, tokens, addresses, titles, usernames or URLs. Jellyfin's own logs are separate.

## Build and test

Use .NET 10 and PowerShell 7 from the project root.

```powershell
dotnet restore src
dotnet run --project tests
./Package.ps1
```

The script produces a DLL-only ZIP and a local rehearsal manifest in dist. Serve only that directory on loopback port 18968 for a disposable server. Use the same plugin GUID for upgrades. See [verification notes](VERIFICATION.md).

## Recovery

Back up plugins/configurations/Imnita.CastingPlaybackReporting.xml before updating. Disable the plugin and restart Jellyfin to revert to stock behaviour. For rollback, shut down Jellyfin, back up the plugin folders, move only this plugin's affected version outside the scanned tree and restore the previous known-good folder and matching XML. Restart and verify the loaded version. Never replace a running DLL. No automatic folder cleanup is included.

Independent community project. No changes to Jellyfin Web, Moonfin or Imnita Intros are required.
