# Imnita Casting Playback Reporting

<img src="imnita-casting.png" alt="Imnita emblem with a wireless Cast display" width="320">

A Jellyfin 12.4 server plugin for Moonfin Google Cast. This preview adds optional admin dashboard cards and playback compatibility settings. Both are off by default. Private diagnostics work independently.

## Install or update

If 0.2.1.0 through 0.2.3.0 shows **NotSupported** on Docker, back up your plugin settings and run **Dashboard → Scheduled Tasks → Update Plugins**. Confirm that 0.2.4.0 or later is installed before restarting Jellyfin at a convenient time. Check for **Active** after startup. The test upgrade from 0.2.3.0 required no uninstall.

In Jellyfin 12.4, open **Dashboard → Plugins → Repositories**. Add **Imnita Casting Playback Reporting** using this URL.

```text
https://raw.githubusercontent.com/Shedlow/Imnita-Casting-Playback-Reporting/main/manifest.json
```

Save, open **Catalog**, select **Imnita Casting Playback Reporting**, install and restart Jellyfin. Open the plugin settings as an administrator. Recording is off by default. No captures are uploaded to GitHub. Keep test files out of public issues.

Already using the feed? Back up your plugin configuration, run **Scheduled Tasks → Update Plugins**, then restart Jellyfin at a convenient time. Open the plugin settings and select **Save settings** after choosing the options below.

## Dashboard reporting

Enable **Show inferred casts** to add “Cast inferred” and the title to an existing idle Moonfin device. The label appears after at least 10 seconds, three advancing completed HLS segments across at least three seconds and a matching server-issued playback ID. It expires about 75 seconds after the last advance. Real playback takes precedence. There is no simulated playback, watch progress or receiver control.

For a richer Devices card, also enable **Show artwork and title details on inferred casts**. This preview displays library artwork, year or episode details and runtime when available. It can retain the card while the phone disconnects if Cast segments keep arriving and Jellyfin can still verify the same login. Logging out ends that association.

“Position unknown” means the receiver has no confirmed playhead in Jellyfin. The stock player clock can show **0:00** even after a seek. The info panel may be empty when Jellyfin has no matching live transcode. Remote controls are hidden on inferred cards.

This only covers matching authenticated Moonfin Chromecast negotiations and CrKey HLS traffic. Missing IDs, direct files, an ambiguous sender, a long pause or a buffered stream can leave the card unlabeled. The plugin edits copies sent to administrators on the dashboard-shaped sessions query and the Sessions WebSocket, so other admin clients consuming these can see the label too. An idle card can linger until refresh. Third-party listener replacements and other Jellyfin versions are unsupported.

## JellyHub
With Show inferred casts on, `GET /ImnitaCasting/Active` lists the same inferred casts for JellyHub. It needs an administrator sign-in or a server API key and is read-only. It gives the member, sending phone, title, episode, how long the cast has run and how long ago video was last fetched. It does not name the receiver, guess a position or change watch history.

## Google Cast quality

| Mode | What happens |
| --- | --- |
| Keep Moonfin settings | Leave negotiation unchanged. |
| Original quality first | Keep the initial request intact. Try a fresh encode on a qualifying retry. Target up to 1080p on recovery. |
| Original quality first · 720p smart display retry | Leave the initial request alone. For a qualifying retry, request up to 1280×720 at 30 fps with H.264 and AAC stereo. Reuse a working fallback on quick recasts. Recommended for a mix of TVs and smart displays such as the [Nest Hub Max](https://developers.google.com/cast/docs/media#nest_hub_max). |
| Compatible up to 1080p | Prefer H.264 and AAC stereo from the first request, retaining compatible streams where possible. Also enables retry recovery. |
| Always re-encode | Request a fresh H.264/AAC encode even for compatible video. Higher server load and possible quality loss. |

If the first HLS segment completes but no more arrive, wait at least eight seconds and cast the same item again within two minutes. A new matching negotiation from that same sender can request a fresh encode once. This is a heuristic. It cannot detect the receiver’s error message, restart casting, fix a failure before the first segment or distinguish switching receivers mid-test. Server permissions, available encoders, client support and existing bandwidth limits still apply. Restore your usual Moonfin bitrate after any low-bitrate test.

In smart display mode, three advancing segments over at least three seconds on a recovery stream let the same user, phone and login recast that video with the same fallback. This lasts two minutes after the last qualifying segment. Repeated requests alone cannot extend it. **If you switch receivers with that phone and video, wait two minutes after stopping to regain original quality.**

The compatibility options apply to all qualifying Moonfin Cast receivers. There is no reliable model identifier in the profile. They add no fixed bitrate ceiling. Depending on mode, the plugin retains up to 512 negotiation records in memory, with user, session, device, item, media source and play identifiers for matching. They age out after ten minutes of inactivity or twelve hours total. They are separate from diagnostic exports and never uploaded.

## Run a comparison

Use a quiet server. A test covers eligible video streams from all viewers.

1. Choose **On my phone or tablet**, select **Start test**, then play a video in Moonfin without casting.
2. Follow the prompts. Use Moonfin to control playback and the plugin to mark each action. You can finish early.
3. Select **Finish test** and **Download test file (.json)**. Save the file before clearing the results.
4. Clear results, choose **Google Cast to a TV or smart display** and repeat with the same video. Note the sender, receiver and app version separately.

No capture runs at startup. Events stay in memory for at most the capture limit plus ten minutes, with up to 2,048 events per capture. Clear removes the current trace. Exported copies remain wherever you save them. Treat them as private. The plugin stores keyed pseudonyms, relative timing, fixed action labels, range categories and coarse hints. It does not export raw headers, tokens, addresses, titles, usernames or URLs. Jellyfin's own logs are separate.

## Build and test

Use .NET 10, Docker and PowerShell 7 from the project root. Extract the compile-time API reference from the pinned official Linux amd64 image. The Windows 12.4 API assembly has a higher assembly version and breaks loading on Docker. The build checks the reference hash and packaging checks the compiled dependency. Only the plugin DLL ships.

```powershell
New-Item -ItemType Directory -Force dist/linuxref | Out-Null
$image = 'jellyfin/jellyfin@sha256:fea863d0cd9ec445985d9c75fc6ed64e38a1d2766cf0c250a33d553f4fc1b771'
$id = docker create --platform linux/amd64 $image
if ($LASTEXITCODE) { throw 'Docker create failed' }
try {
    docker cp "${id}:/jellyfin/Jellyfin.Api.dll" dist/linuxref/Jellyfin.Api.dll
    if ($LASTEXITCODE) { throw 'API extraction failed' }
} finally { docker rm -v $id }
dotnet restore src
dotnet run --project tests
./Package.ps1
```

The script produces a DLL-only ZIP and a local rehearsal manifest in dist. Serve only that directory on loopback port 18968 for a disposable server. Use the same plugin GUID for upgrades. After uploading a tested release ZIP, run `./VerifyRelease.ps1` before updating the public manifest. See [verification notes](VERIFICATION.md).

## Recovery

Back up plugins/configurations/Imnita.CastingPlaybackReporting.xml before updating. Disable the plugin and restart Jellyfin to revert to stock behaviour. For rollback, shut down Jellyfin, back up the plugin folders, move only this plugin's affected version outside the scanned tree and restore the previous known-good folder and matching XML. Restart and verify the loaded version. Never replace a running DLL. No automatic folder cleanup is included.

Independent community project. No changes to Jellyfin Web, Moonfin or Imnita Intros are required.
