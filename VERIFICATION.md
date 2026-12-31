# Verification notes

Reference server [12.4](https://github.com/jellyfin/jellyfin/tree/83d0d0e7f76e23e2e085c8ff67d28b772d35967d) and [Web](https://github.com/jellyfin/jellyfin-web/tree/0a580ce8df89282dfd120b6d5efb8e106da23bd5). Package target Jellyfin.Controller 12.4.0, .NET 10.

## Draft 0.2.6.0: cast list for JellyHub
Adds the read-only `GET /ImnitaCasting/Active`. The 46 ledger and capture checks pass, including the new timing check. The full plugin has not been compiled or run against Jellyfin 12.4 yet, because the pinned server assembly was not available on the development PC. Before release: build it, call the endpoint with a server key, a signed-in administrator, a restricted administrator and a normal member (must be refused), with reporting on and off, and confirm watch history and the dashboard are unchanged.

## Preview 0.2.5.0

All 45 automated checks passed. The labs used generated media, simulated Moonfin negotiations and Cast HLS requests. These tests do not measure decoder behaviour on physical receivers.

- Upgraded 0.2.4.0 through a local catalog in the Linux amd64 Jellyfin 12.4 Docker image. Confirmed Active status after container restart and compared the installed assembly and image endpoint against the local DLL and transparent PNG by SHA-256.
- Simulated a first segment stall, a retry after eight seconds, sustained delivery and two quick recasts. The original request retained its 1920-pixel width limit. FFprobe found 1280×720 H.264 with two-channel AAC on the recovery and the next cast. A normal playback request kept its original profile.
- Checked the richer card over the admin sessions API and WebSocket. The sample item included a title, runtime and retrievable image. No seek controls, queue, asserted playhead or changed watch history were observed. Filtered and non-admin requests omitted the inferred playback.
- The card survived a sender disconnect and a fresh dashboard query. The stock web interface displayed 0:00 for missing position and the info panel could be empty. The tests did not verify live hardware transcode statistics.
- On Windows and Linux, logging out cleared the inferred card. Signing back in and casting the same item immediately produced a single new card. On Linux, native playback took priority and its stop left no stale title. On both platforms the card expired after delivery stopped.

## Disposable Windows server

- Installed private rehearsal version 1.0.0.0 through the catalog API from a loopback repository. Restarted and verified the plugin page resource and default settings.
- Saved a nine-minute limit, started a capture and marked play. Advertised 1.0.1.0 locally and ran Update Plugins. Restarted and verified one loaded version, preserved limit, empty inactive capture and automatic removal of the older folder. Repeated the update task.
- Verified anonymous access returned 401 and a signed-in non-admin received 403.
- Played an artificial eight-second MP4 via the video endpoint. Full GET returned 200 with one direct event and one completion. A 10,000-byte range returned 206 with one pair. HEAD and a 100-byte range produced no extra events.

## Preview 0.1.0.0

Downloaded the ZIP through the loopback feed and verified the manifest checksum. Uninstalled the rehearsal build via Jellyfin and installed the preview via catalog. After restart Jellyfin reported 0.1.0.0 active, retained the nine-minute setting and discarded old events. The installed DLL matched the build by SHA-256. Two HLS segments returned 200 and yielded sequence 0 and 1 with one completion each. An unsupported capture label returned 400. The stock sessions endpoint remained available.

The HTML returned by Jellyfin passed a JavaScript smoke test with simulated page elements and API client. A full browser test remains outstanding.

## Outstanding before stable release

Verify the settings UI, receiver-driven HLS, aborted requests, proxy buffering, downloads, queue preloading, multiple users, concurrent sessions and late native reports. Repeat with real Moonfin senders, receivers and Intros installed on a compatible test instance. Check skipped upgrades, duplicate copies, invalid ABI and checksum, interrupted download, read-only configuration and rollback. Check label clearing after a sender disappears, conflicts with other session listeners, API-key exclusions and duplicate registrations. Keep the integration opt-in until physical receiver and browser testing is complete.

## Guided preview 0.1.1.0

Ran Update Plugins from 0.1.0.0 using a local feed. After restart only 0.1.1.0 remained and the saved nine-minute limit persisted. Exercised the settings script returned by Jellyfin using simulated DOM controls connected to the running 12.4 API. Confirmed a direct video request, completion, five guided marks, JSON download payload and clear. Physical Google Cast and the rendered settings page still need field testing.

## 0.2.1.0 dashboard and compatibility preview

On a disposable Jellyfin 12.4 Windows instance, upgraded 0.1.1.0 through a local 0.2.0.0 development build to 0.2.1.0 using Update Plugins. Only the new folder remained and the saved diagnostic duration survived. Verified the installed assembly against the Release output. All 18 capture and inference checks passed.

The integration test used a synthetic Moonfin sender, test users, locally generated footage and an HTTP client simulating Cast segment requests. It exercised the actual Jellyfin playback negotiation, HLS, session APIs and WebSocket. The sender and receiver were simulated. This is not a physical receiver certification.

- A single first segment followed by a new negotiation after nine seconds requested H.264, AAC and no video/audio stream copy in recovery mode. The initial request retained the original profile. Always re-encode also requested no video stream copy.
- The compatibility setting preserved the bitrate allowance of the test request. FFprobe measured 1920×1080 H.264 and two-channel AAC in a segment produced from 3840×2160 HEVC and 5.1 AC-3. A non-Cast negotiation retained its original codecs.
- The label was absent before the grace period and visible on the existing admin dashboard row afterwards. NowPlayingItem remained empty. A device-filtered admin request and a non-admin request did not receive the label.
- With a connected admin WebSocket using keep-alives, the label appeared and was cleared on natural expiry. The REST result also cleared. An earlier simulated connection without keep-alives was dropped by Jellyfin after 60 seconds.
- The embedded settings script was exercised against the server with simulated DOM controls. All four modes and the independent checkbox saved correctly. The browser layout and physical device behavior remain unverified for this version.

## 0.2.2.0 smart display retry

Updated from 0.2.1.0 by the local Update Plugins task. All 18 automated checks passed. The settings page script saved all five modes through the real API using simulated form controls. A synthetic 1080p H.264 High 10 level 5 source with 5.1 FLAC was negotiated using a Moonfin-shaped Cast profile. With smart display retry enabled, the first request retained its existing constraints. After one completed segment and a nine-second wait, a matching new request disabled stream copying. FFprobe confirmed 1280x720, 8-bit H.264 High level 4.1, 24 fps and AAC-LC stereo. The original frame rate was below the 30 fps ceiling. The plugin does not know the receiver model. Tests on physical devices are still required.

## 0.2.3.0 retry history

Reproduced a false recovery on the 0.2.2.0 ledger after advancing to segment five and seeking to zero. The dashboard resets its progress after large backward seeks and long pauses. The retry decision now retains separate startup history for the life of that play ID. Any completed nonzero segment disqualifies recovery. A duplicate zero cannot extend the window. Concurrent dashboard updates also serialize access to each connection's previous labels.

All 25 automated checks passed, including the inclusive 8–120 second window and 64 concurrent retry attempts. On the disposable server, Update Plugins upgraded 0.2.2.0 to 0.2.3.0. Only the new plugin remained after lab restart and its DLL matched the release build. The simulated smart display retry still produced 1280×720 8-bit H.264 level 4.1 and stereo AAC. The simulated dashboard showed a single inferred row over REST and WebSocket with no native playing item. Filtered and non-admin REST queries omitted the label. Physical receiver tests remain outstanding.

## 0.2.4.0 Docker compatibility

Reproduced the 0.2.3.0 NotSupported startup failure in the official jellyfin/jellyfin:12.4 amd64 image pinned in README.md. Both lab servers reported Jellyfin 12.4.0. The Windows API assembly version was 12.0.0.0 and the Linux image supplied 1.0.0.0. The new build uses the latter and retains the 12.4.0.0 server ABI. A negative build test rejected the Windows reference. All 25 automated tests passed.

- The isolated Linux Update Plugins task installed 0.2.4.0 over the failed version from a loopback feed. Only 0.2.4.0 remained. The installed DLL matched the release build. Two subsequent container starts reported Active and enabled integration support. The temporary repository needed reconnection after the first container restart. A repeat catalog fetch succeeded on the second.
- Simulated Moonfin Cast and ordinary playback using generated media. The ordinary request retained the sender profile. FFprobe measured H.264 level 4.1 and AAC stereo at 1280×720 for smart display retry and 1920×1080 for a 4K source in TV compatibility mode.
- A single inferred admin label appeared and expired over REST and WebSocket. Filtered and non-admin REST responses omitted it. No native playing item was created.
- The same ZIP upgraded the Windows 12.4 lab, retained settings and passed the simulated Cast retry. These checks did not exercise physical Cast hardware.
