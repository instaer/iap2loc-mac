#!/usr/bin/env bash
# Smoke-test the distributed DMG, not only the working tree.
# Headless GitHub runners cannot test iPhone pairing, RFCOMM or MFi auth.
set -euo pipefail

if [[ $# -ne 2 ]]; then
  echo "Usage: $0 path/to/package.dmg arm64|x64" >&2
  exit 2
fi

DMG="$(cd "$(dirname "$1")" && pwd)/$(basename "$1")"
ARCH="$2"
case "$ARCH" in
  arm64) OS_ARCH="arm64" ;;
  x64) OS_ARCH="x86_64" ;;
  *) echo "Unknown architecture: $ARCH" >&2; exit 2 ;;
esac

actual_arch="$(uname -m)"
if [[ "$actual_arch" != "$OS_ARCH" ]]; then
  echo "Runner mismatch: expected $OS_ARCH, got $actual_arch" >&2
  exit 1
fi

(
  cd "$(dirname "$DMG")"
  shasum -a 256 -c SHA256SUMS
)
hdiutil verify "$DMG"

MOUNT="$(mktemp -d -t iap2loc-smoke)"
LOG="$(mktemp -t iap2loc-http)"
HTML="$(mktemp -t iap2loc-html)"
STATE="$(mktemp -t iap2loc-state)"
CONFIG_DIR="$(mktemp -d -t iap2loc-config)"
CONFIG="$CONFIG_DIR/iap2loc.json"
server_pid=""
cleanup() {
  if [[ -n "$server_pid" ]]; then
    kill "$server_pid" 2>/dev/null || true
    wait "$server_pid" 2>/dev/null || true
  fi
  hdiutil detach -quiet "$MOUNT" >/dev/null 2>&1 || true
  rm -rf "$MOUNT" "$CONFIG_DIR"
  rm -f "$LOG" "$HTML" "$STATE"
}
trap cleanup EXIT

hdiutil attach -quiet -readonly -nobrowse -mountpoint "$MOUNT" "$DMG"
for required in LICENSE README-macOS.md source.tar.gz; do
  test -f "$MOUNT/$required"
done
# The CI DMG ships both flavours, the release DMG ships one; verify every bundle present.
app_count=0
for bundle in "$MOUNT"/*.app; do
  [[ -d "$bundle" ]] || continue
  codesign --verify --deep --strict "$bundle"
  app_count=$((app_count + 1))
done
test "$app_count" -ge 1

APP="$MOUNT/iap2loc-mac.app"
test -d "$APP"
BIN="$APP/Contents/MacOS/iap2loc"
test -x "$BIN"
test -f "$APP/Contents/MacOS/libiap2macbt.dylib"
test -n "$(/usr/libexec/PlistBuddy -c 'Print :NSBluetoothAlwaysUsageDescription' "$APP/Contents/Info.plist")"
file "$BIN"
file "$APP/Contents/MacOS/libiap2macbt.dylib"
file "$BIN" | grep -q "$OS_ARCH"
lipo -archs "$APP/Contents/MacOS/libiap2macbt.dylib" | grep -q arm64
lipo -archs "$APP/Contents/MacOS/libiap2macbt.dylib" | grep -q x86_64

"$BIN" --help | grep -q iap2loc
PROBE="$APP/Contents/MacOS/iap2loc-bt-probe"
test -x "$PROBE"
codesign --verify --strict "$PROBE"
lipo -archs "$PROBE" | grep -q "$OS_ARCH"
"$PROBE" --help | grep -q fresh-sync
# Do not assume a physical Bluetooth adapter or paired iPhone on GitHub runners.

PORT=18738

start_server() {
  PORT=$((PORT + 1))
  BASE="http://127.0.0.1:$PORT"
  IAP2LOC_NO_BROWSER=1 "$BIN" serve --port "$PORT" --config "$CONFIG" > "$LOG" 2>&1 &
  server_pid=$!
  for ((tries=0; tries<50; tries++)); do
    if curl --silent --fail --max-time 2 "$BASE/api/state" > /dev/null 2>&1; then
      return 0
    fi
    if ! kill -0 "$server_pid" 2>/dev/null; then
      echo "Web server exited unexpectedly" >&2
      cat "$LOG" >&2
      exit 1
    fi
    sleep 0.25
  done
  echo "Web server did not become ready" >&2
  cat "$LOG" >&2
  exit 1
}

stop_server() {
  kill "$server_pid"
  wait "$server_pid" 2>/dev/null || true
  server_pid=""
}

start_server
# Assert the packaged server binds all IPv4 interfaces, not only loopback.
lsof -nP -a -p "$server_pid" -iTCP:"$PORT" -sTCP:LISTEN | grep -F "*:$PORT (LISTEN)"
lan_ip="$(ifconfig | awk '$1 == "inet" && $2 !~ /^127\./ && !found { print $2; found=1 }')"
if [[ -n "$lan_ip" ]]; then
  curl --noproxy '*' --silent --show-error --fail --max-time 5 "http://$lan_ip:$PORT/api/state" > /dev/null
fi
curl --silent --show-error --fail --max-time 5 "http://127.0.0.1:$PORT/" -o "$HTML"
grep -qi html "$HTML"
curl --silent --show-error --fail --max-time 5 "http://127.0.0.1:$PORT/api/state" -o "$STATE"
python3 -m json.tool "$STATE" > /dev/null

# Exercise path persistence with empty placeholder files, never real credentials.
grep -q 'id="saveMfiDirectory"' "$HTML"
mfi_get() { curl --silent --show-error --fail --max-time 5 "$BASE/api/mfi-config"; }
mfi_save() {
  python3 -c 'import json,sys; print(json.dumps({"directory":sys.argv[1]}))' "$1" |
    curl --silent --show-error --fail --max-time 5 -H 'Content-Type: application/json' \
      --data-binary @- "$BASE/api/mfi-config"
}
assert_mfi() {
  python3 -c 'import json,sys; r=json.load(sys.stdin); r=r.get("settings",r); assert r["directory"] == (sys.argv[1] or None),r; assert r["filesPresent"] == (sys.argv[2]=="true"),r' "$1" "$2"
}
A="$CONFIG_DIR/identity first"
B="$CONFIG_DIR/identity second"
mkdir -p "$A" "$B"
touch "$A/certificate.p7b" "$A/identity.pk8" "$B/certificate.p7b" "$B/identity.pk8"

mfi_get | assert_mfi "" false
mfi_save "$A" | assert_mfi "$A" true
python3 -c 'import json,sys; assert json.load(open(sys.argv[1]))["mfiIdentityDirectory"] == sys.argv[2]' "$CONFIG" "$A"
stop_server
start_server
mfi_get | assert_mfi "$A" true

mfi_save "$CONFIG_DIR/missing" | python3 -c 'import json,sys; assert json.load(sys.stdin)["ok"] is False'
mfi_get | assert_mfi "$A" true
mfi_save "$B" | assert_mfi "$B" true
stop_server
start_server
mfi_get | assert_mfi "$B" true

rm "$B/identity.pk8"
mfi_get | assert_mfi "$B" false
curl --silent --show-error --fail --max-time 5 -H 'Content-Type: application/json' \
  -d '{"transport":"tcp","host":"127.0.0.1","port":1}' "$BASE/api/sessions" |
  python3 -c 'import json,sys; r=json.load(sys.stdin); assert r["ok"] is False and "MFi" in r["error"],r'

mfi_save "" | assert_mfi "" false
stop_server
start_server
mfi_get | assert_mfi "" false
echo "PASS: $ARCH DMG hashes, mount, signatures, architecture, CLI, LAN listener, web/API and MFi directory save, restart, replace, missing files and clear."
