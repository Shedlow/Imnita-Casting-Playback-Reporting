# Verification notes

Reference server [12.4](https://github.com/jellyfin/jellyfin/tree/83d0d0e7f76e23e2e085c8ff67d28b772d35967d) and [Web](https://github.com/jellyfin/jellyfin-web/tree/0a580ce8df89282dfd120b6d5efb8e106da23bd5). Package target Jellyfin.Controller 12.4.0, .NET 10.

## Disposable Windows server

- Installed private rehearsal version 1.0.0.0 through the catalog API from a loopback repository. Restarted and verified the plugin page resource and default settings.
- Saved a nine-minute limit, started a capture and marked play. Advertised 1.0.1.0 locally and ran Update Plugins. Restarted and verified one loaded version, preserved limit, empty inactive capture and automatic removal of the older folder. Repeated the update task.
- Verified anonymous access returned 401 and a signed-in non-admin received 403.
- Played an artificial eight-second MP4 via the video endpoint. Full GET returned 200 with one direct event and one completion. A 10,000-byte range returned 206 with one pair. HEAD and a 100-byte range produced no extra events.

## Preview 0.1.0.0

Downloaded the ZIP through the loopback feed and verified the manifest checksum. Uninstalled the rehearsal build via Jellyfin and installed the preview via catalog. After restart Jellyfin reported 0.1.0.0 active, retained the nine-minute setting and discarded old events. The installed DLL matched the build by SHA-256. Two HLS segments returned 200 and yielded sequence 0 and 1 with one completion each. An unsupported capture label returned 400. The stock sessions endpoint remained available.

The HTML returned by Jellyfin passed a JavaScript smoke test with simulated page elements and API client. A full browser test remains outstanding.

## Outstanding before stable release

Verify the settings UI, receiver-driven HLS, aborted requests, proxy buffering, downloads, queue preloading, multiple users, concurrent sessions and late native reports. Repeat with real Moonfin senders, receivers and Intros installed on a compatible test instance. Check skipped upgrades, duplicate copies, invalid ABI and checksum, interrupted download, read-only configuration and rollback. No dashboard projection ships here. Require proven receiver evidence and correct attribution before adding labels. Verify identical admin-only visibility and timely clearing in both REST and live updates before enabling any projection.

## Guided preview 0.1.1.0

Ran Update Plugins from 0.1.0.0 using a local feed. After restart only 0.1.1.0 remained and the saved nine-minute limit persisted. Exercised the settings script returned by Jellyfin using simulated DOM controls connected to the running 12.4 API. Confirmed a direct video request, completion, five guided marks, JSON download payload and clear. Physical Google Cast and the rendered settings page still need field testing.
