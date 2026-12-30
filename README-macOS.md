# iap2loc for macOS

See the [project README](https://github.com/instaer/iap2loc-mac#readme) for installation, MFi setup, and updates.

- Platform: Apple Silicon macOS 13 or later.
- Install the app from the [latest DMG](https://github.com/instaer/iap2loc-mac/releases/latest).
- The web console opens at `http://127.0.0.1:8737/` and is accessible on the local network.
- Use your own authorized MFi certificate and private key; the app does not include either.
- Save the credential directory once. Offline validation checks the PKCS#7 certificate, P-256 PKCS#8 key, validity dates, and matching signature. iOS makes the final authentication decision.
- Update from the console. The installed application is replaced and restarted; local settings remain intact.

If Bluetooth pairing fails, open Settings → Bluetooth on the unlocked iPhone and retry. If necessary, connect over USB and trust the Mac before retrying wireless pairing. Match the device's Bluetooth address when names are ambiguous.

## Diagnostic commands

Run from the app's `Contents/MacOS` directory:

```sh
./iap2loc devices
./iap2loc run --transport bt --mac AA:BB:CC:DD:EE:FF --probe --connect-timeout 35
./iap2loc-bt-probe cached-sync AA:BB:CC:DD:EE:FF
```

The DMG is ad-hoc signed and not Apple-notarized. CI does not emulate a physical iPhone or MFi acceptance. The bundled source corresponds to the build and retains the upstream GPL-3.0 license.
