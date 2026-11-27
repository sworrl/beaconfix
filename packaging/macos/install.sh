#!/bin/bash
# BeaconFix on macOS: build BeaconFix.app, put it in ~/Applications, start the menu-bar tray and a field server at login.
#
#   packaging/macos/install.sh                 build + install + (re)start both LaunchAgents
#   packaging/macos/install.sh --no-field-server
#   packaging/macos/install.sh --uninstall     stop and remove the agents and the app (keeps the data)
#
# No sudo, no Homebrew: Qt comes from aqtinstall (~/Qt), CMake/Ninja from a venv, OpenSSL built into ~/.local/openssl.
# Override with QT_DIR=…, OPENSSL_DIR=…, CMAKE=….
#
# The tray runs as you (data in ~/.local/state/beaconfix, settings in ~/Library/Preferences). The field server is a
# second, headless BeaconFix (--field-server) with its own home, so it never touches the tray's database:
#   ~/Library/Application Support/BeaconFix Field Server   (HOME + CFFIXED_USER_HOME for that process)
# Its LAN API listens on 47832 (the tray's is 47822). Logs: ~/Library/Logs/BeaconFix/.
set -euo pipefail

SRC="$(cd "$(dirname "$0")/../.." && pwd)"
QT_VER="${QT_VER:-6.8.3}"
QT_DIR="${QT_DIR:-$HOME/Qt/$QT_VER/macos}"
OPENSSL_DIR="${OPENSSL_DIR:-$HOME/.local/openssl}"
VENV="${VENV:-$HOME/.local/bfx-venv}"
CMAKE="${CMAKE:-$VENV/bin/cmake}"
BUILD="${BUILD:-$SRC/build-macos}"
APP_DEST="$HOME/Applications/BeaconFix.app"
AGENTS="$HOME/Library/LaunchAgents"
LOGS="$HOME/Library/Logs/BeaconFix"
FS_HOME="$HOME/Library/Application Support/BeaconFix Field Server"
FS_PORT="${FS_PORT:-47832}"
TRAY_LABEL=org.sworrl.beaconfix.tray
FS_LABEL=org.sworrl.beaconfix.fieldserver
FIELD_SERVER=1

for a in "$@"; do
  case "$a" in
    --no-field-server) FIELD_SERVER=0 ;;
    --uninstall)
      for l in "$TRAY_LABEL" "$FS_LABEL"; do launchctl bootout "gui/$(id -u)/$l" 2>/dev/null || true; rm -f "$AGENTS/$l.plist"; done
      rm -rf "$APP_DEST"; rm -f "$HOME/.local/bin/beaconfix"
      echo "Removed. Data kept: ~/.local/state/beaconfix, ~/Library/Preferences/sworrl, \"$FS_HOME\"."; exit 0 ;;
    -h|--help) sed -n 2,14p "$0"; exit 0 ;;
    *) echo "unknown option $a" >&2; exit 2 ;;
  esac
done

# ── Toolchain (user-local, no sudo) ─────────────────────────────────────────
if [ ! -x "$CMAKE" ]; then
  python3 -m venv "$VENV"; "$VENV/bin/pip" install -q --upgrade pip; "$VENV/bin/pip" install -q cmake ninja aqtinstall
fi
[ -d "$QT_DIR" ] || "$VENV/bin/aqt" install-qt mac desktop "$QT_VER" clang_64 -O "$HOME/Qt"
if [ ! -f "$OPENSSL_DIR/lib/libcrypto.dylib" ]; then
  mkdir -p "$HOME/.local/src"; cd "$HOME/.local/src"
  [ -d openssl-3.0.15 ] || { curl -fsSLO https://github.com/openssl/openssl/releases/download/openssl-3.0.15/openssl-3.0.15.tar.gz; tar xzf openssl-3.0.15.tar.gz; }
  cd openssl-3.0.15
  ./Configure "darwin64-$(uname -m)-cc" --prefix="$OPENSSL_DIR" no-tests shared >/dev/null
  make -j"$(sysctl -n hw.ncpu)" >/dev/null && make install_sw >/dev/null
fi

# ── Build ───────────────────────────────────────────────────────────────────
# Some Command Line Tools installs ship libc++ only inside the SDK and clang never looks there: point at it
CXXFLAGS_EXTRA=""
if ! printf '#include <utility>\n' | clang++ -x c++ -std=c++17 -fsyntax-only - 2>/dev/null; then
  CXXFLAGS_EXTRA="-isystem $(xcrun --show-sdk-path)/usr/include/c++/v1"
fi
"$CMAKE" -S "$SRC" -B "$BUILD" -G Ninja -DCMAKE_MAKE_PROGRAM="$VENV/bin/ninja" -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_CXX_FLAGS="$CXXFLAGS_EXTRA" \
  -DCMAKE_PREFIX_PATH="$QT_DIR" -DOPENSSL_ROOT_DIR="$OPENSSL_DIR" -DCMAKE_OSX_DEPLOYMENT_TARGET=12.0
"$CMAKE" --build "$BUILD" --target beaconfix -j"$(sysctl -n hw.ncpu)"
APP="$BUILD/BeaconFix.app"

# Icon: data/icons/hicolor → beaconfix.icns
ICONSET="$BUILD/beaconfix.iconset"; rm -rf "$ICONSET"; mkdir -p "$ICONSET"
for s in 16 32 128 256; do
  cp "$SRC/data/icons/hicolor/${s}x${s}/apps/beaconfix.png" "$ICONSET/icon_${s}x${s}.png"
  d=$((s*2)); [ -f "$SRC/data/icons/hicolor/${d}x${d}/apps/beaconfix.png" ] && cp "$SRC/data/icons/hicolor/${d}x${d}/apps/beaconfix.png" "$ICONSET/icon_${s}x${s}@2x.png"
done
mkdir -p "$APP/Contents/Resources"; iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/beaconfix.icns"

# Qt frameworks, the SQLite driver and OpenSSL into the bundle, then an ad-hoc signature (needed on every Mac)
[ -d "$APP/Contents/Frameworks/QtCore.framework" ] || "$QT_DIR/bin/macdeployqt" "$APP" -always-overwrite >/dev/null 2>&1 || true
# Qt's OpenSSL TLS plugin opens libssl/libcrypto by name at run time: ship both (TLS 1.3; SecureTransport stops at 1.2)
FW="$APP/Contents/Frameworks"
for l in libssl.3.dylib libcrypto.3.dylib; do cp -f "$OPENSSL_DIR/lib/$l" "$FW/$l"; chmod u+w "$FW/$l"; install_name_tool -id "@rpath/$l" "$FW/$l"; done
install_name_tool -change "$OPENSSL_DIR/lib/libcrypto.3.dylib" "@loader_path/libcrypto.3.dylib" "$FW/libssl.3.dylib"
ln -sf libssl.3.dylib "$FW/libssl.dylib"; ln -sf libcrypto.3.dylib "$FW/libcrypto.dylib"
# grpcurl for the Starlink tier (the dish's GPS), next to the binary so the field server finds it too
GRPCURL_VER=1.9.1
if [ ! -x "$HOME/.local/bin/grpcurl" ]; then
  mkdir -p "$HOME/.local/bin"; G="$(mktemp -d)"
  curl -fsSLo "$G/g.tgz" "https://github.com/fullstorydev/grpcurl/releases/download/v$GRPCURL_VER/grpcurl_${GRPCURL_VER}_osx_$(uname -m).tar.gz"
  tar xzf "$G/g.tgz" -C "$G" grpcurl && install -m 755 "$G/grpcurl" "$HOME/.local/bin/grpcurl"; rm -rf "$G"
fi
cp -f "$HOME/.local/bin/grpcurl" "$APP/Contents/MacOS/grpcurl"
mkdir -p "$APP/Contents/tools" && install -m 755 "$SRC/tools/beaconfix-net-tester.py" "$APP/Contents/tools/beaconfix-net-tester.py"
# Only the SQLite driver is used; the others need client libraries this Mac does not have
find "$APP/Contents/PlugIns/sqldrivers" -type f ! -name 'libqsqlite.dylib' -delete 2>/dev/null || true
# Sign a copy outside the checkout: a synced Documents folder keeps adding Finder info, which codesign refuses
STAGE="$(mktemp -d)"; ditto --norsrc --noextattr --noqtn "$APP" "$STAGE/BeaconFix.app"
xattr -cr "$STAGE/BeaconFix.app"
codesign --force --deep --sign - "$STAGE/BeaconFix.app"

# ── Install ─────────────────────────────────────────────────────────────────
for l in "$TRAY_LABEL" "$FS_LABEL"; do launchctl bootout "gui/$(id -u)/$l" 2>/dev/null || true; done
pkill -f "BeaconFix.app/Contents/MacOS/BeaconFix" 2>/dev/null || true
mkdir -p "$HOME/Applications" "$AGENTS" "$LOGS" "$HOME/.local/bin"
rm -rf "$APP_DEST"; ditto "$STAGE/BeaconFix.app" "$APP_DEST"; rm -rf "$STAGE"
BIN="$APP_DEST/Contents/MacOS/BeaconFix"
ln -sf "$BIN" "$HOME/.local/bin/beaconfix"

cat > "$AGENTS/$TRAY_LABEL.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>Label</key><string>$TRAY_LABEL</string>
  <key>ProgramArguments</key><array><string>$BIN</string><string>--tray</string></array>
  <key>EnvironmentVariables</key><dict><key>DYLD_LIBRARY_PATH</key><string>$APP_DEST/Contents/Frameworks</string></dict>
  <key>RunAtLoad</key><true/>
  <key>KeepAlive</key><dict><key>SuccessfulExit</key><false/></dict>
  <key>LimitLoadToSessionType</key><string>Aqua</string>
  <key>ProcessType</key><string>Interactive</string>
  <key>StandardOutPath</key><string>$LOGS/tray.log</string>
  <key>StandardErrorPath</key><string>$LOGS/tray.log</string>
</dict></plist>
EOF
launchctl bootstrap "gui/$(id -u)" "$AGENTS/$TRAY_LABEL.plist"

if [ "$FIELD_SERVER" = 1 ]; then
  mkdir -p "$FS_HOME"; chmod 700 "$FS_HOME"
  cat > "$AGENTS/$FS_LABEL.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>Label</key><string>$FS_LABEL</string>
  <key>ProgramArguments</key><array><string>$BIN</string><string>--field-server</string></array>
  <key>EnvironmentVariables</key><dict>
    <key>HOME</key><string>$FS_HOME</string>
    <key>CFFIXED_USER_HOME</key><string>$FS_HOME</string>
    <key>BEACONFIX_API_PORT</key><string>$FS_PORT</string>
    <key>QT_ENABLE_REGEXP_JIT</key><string>0</string>
    <key>DYLD_LIBRARY_PATH</key><string>$APP_DEST/Contents/Frameworks</string>
  </dict>
  <key>RunAtLoad</key><true/>
  <key>KeepAlive</key><true/>
  <key>ThrottleInterval</key><integer>10</integer>
  <key>Nice</key><integer>5</integer>
  <key>ProcessType</key><string>Background</string>
  <key>StandardOutPath</key><string>$LOGS/field-server.log</string>
  <key>StandardErrorPath</key><string>$LOGS/field-server.log</string>
</dict></plist>
EOF
  launchctl bootstrap "gui/$(id -u)" "$AGENTS/$FS_LABEL.plist"
fi

echo "Installed $APP_DEST (CLI: ~/.local/bin/beaconfix)"
echo "  tray          launchctl kickstart -k gui/$(id -u)/$TRAY_LABEL     log $LOGS/tray.log"
[ "$FIELD_SERVER" = 1 ] && echo "  field server  launchctl kickstart -k gui/$(id -u)/$FS_LABEL  log $LOGS/field-server.log  API :$FS_PORT"
echo "Enrol the field server with your hub (it must be stopped while enrolling):"
echo "  launchctl bootout gui/$(id -u)/$FS_LABEL"
echo "  HOME=\"$FS_HOME\" CFFIXED_USER_HOME=\"$FS_HOME\" beaconfix --node --enroll 'bfs3:…'"
echo "  launchctl bootstrap gui/$(id -u) $AGENTS/$FS_LABEL.plist"
