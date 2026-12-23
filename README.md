# Imnita Casting Playback Reporting

A server plugin for Jellyfin 12.4. The first milestone is to learn which requests distinguish Google Cast from native Moonfin playback. **This build only collects diagnostics.** It leaves the Devices widget, sessions, playback history and remote controls alone.

## Run a comparison

Use a test account, a short video and a quiet server. Ask other viewers before testing because a capture covers all eligible streams on the server.

1. Open the plugin settings as an administrator. Leave the limit at five minutes for a short test.
2. Choose **native**, press **Start**, then play the video on the phone without casting. Mark play, pause for 60 seconds, mark pause and resume as they happen, then stop playback.
3. Press **Stop** in the plugin and **Export JSON**. Check the event count. Each new capture replaces the last one.
4. Choose **cast** and repeat with the same video and phone connected to a Google Cast receiver. Keep notes on sender version, receiver type and the order of actions separately.
5. Compare direct and HLS requests, response codes, segment sequence and receiver hints. A receiver hint alone cannot identify a cast. Empty traces may indicate missing authenticated context or a different route.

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
