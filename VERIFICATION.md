# Verification notes

Reference server [12.4](https://github.com/jellyfin/jellyfin/tree/83d0d0e7f76e23e2e085c8ff67d28b772d35967d) and [Web](https://github.com/jellyfin/jellyfin-web/tree/0a580ce8df89282dfd120b6d5efb8e106da23bd5). Package target Jellyfin.Controller 12.4.0, .NET 10.

## Disposable Windows server

- Installed private rehearsal version 1.0.0.0 through the catalog API from a loopback repository. Restarted and verified the plugin page resource and default settings.
- Saved a nine-minute limit, started a capture and marked play. Advertised 1.0.1.0 locally and ran Update Plugins. Restarted and verified one loaded version, preserved limit, empty inactive capture and automatic removal of the older folder. Repeated the update task.
- Verified anonymous access returned 401 and a signed-in non-admin received 403.
- Played an artificial eight-second MP4 via the video endpoint. Full GET returned 200 with one direct event and one completion. A 10,000-byte range returned 206 with one pair. HEAD and a 100-byte range produced no extra events.

## Outstanding before stable release

Verify the settings UI, HLS, aborted requests, proxy buffering, downloads, queue preloading, multiple users, concurrent sessions and late native reports. Repeat with real Moonfin senders, receivers and Intros installed on a compatible test instance. Check skipped upgrades, duplicate copies, invalid ABI and checksum, interrupted download, read-only configuration and rollback. No dashboard projection ships here. Require proven receiver evidence and correct attribution before adding labels. Verify identical admin-only visibility and timely clearing in both REST and live updates before enabling any projection.
