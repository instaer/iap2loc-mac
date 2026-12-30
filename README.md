# iap2loc-mac

A macOS-only fork of [iap2loc](https://github.com/D1ngtalk/iap2loc) for testing external GPS location via Bluetooth iAP2 on your own iPhone.

## Install

Download the [latest release](https://github.com/instaer/iap2loc-mac/releases/latest) for Apple Silicon, open the DMG, and drag `iap2loc-mac.app` into Applications. Launch the app and allow Bluetooth access.

Open [the web console](http://127.0.0.1:8737/) on your Mac, or use `http://<Mac-LAN-IP>:8737/` from another device on the same trusted network. The console has no login protection.

## Use

1. Keep your iPhone nearby and unlocked. Refresh the device list, select your iPhone, and confirm pairing on both devices if prompted.
2. Enter the local folder containing your authorized `certificate.p7b` and `identity.pk8`, then save. The app checks the files, certificate validity dates, key matching, and signing offline.
3. Connect. Once MFi authentication and the location subscription succeed, select a location or route and apply it.

The directory is saved locally and can be changed or cleared at any time. Credentials are not bundled or uploaded. Offline checks do not guarantee acceptance by iOS.

## Updates

Use **Check for updates** in the web console to find and install the latest stable GitHub release. The app verifies the DMG checksum and bundle signature, then replaces itself and restarts. Local settings are preserved; old application versions are not retained.

## Build

GitHub Actions builds the Apple Silicon DMG using .NET 10 and Xcode. The app is ad-hoc signed, not Apple-notarized. Bluetooth/iAP2 connectivity has been tested on physical devices; end-to-end MFi authentication and location still require your own device test.

GPL-3.0 · Based on [D1ngtalk/iap2loc](https://github.com/D1ngtalk/iap2loc).
