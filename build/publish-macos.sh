#!/bin/sh
set -eu
cd "$(dirname "$0")/.."

case "${1:-$(uname -m)}" in
    arm64|osx-arm64) rid=osx-arm64 ;;
    x86_64|osx-x64) rid=osx-x64 ;;
    *) echo "Usage: $0 [osx-arm64|osx-x64]" >&2; exit 2 ;;
esac

project=src/LiveMaker.Player/LiveMaker.Player.csproj
app="artifacts/$rid/LiveMaker Player.app"
version=$(dotnet msbuild "$project" -nologo -getProperty:Version)
dotnet publish "$project" -c Release -r "$rid" --self-contained true \
    -p:PublishSingleFile=true -p:DebugType=embedded -o "$app/Contents/MacOS"

cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
    <key>CFBundleExecutable</key><string>LiveMaker.Player</string>
    <key>CFBundleIdentifier</key><string>org.livemakerplayer.player</string>
    <key>CFBundleName</key><string>LiveMaker Player</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>${version%%-*}</string>
    <key>CFBundleVersion</key><string>${version%%-*}</string>
    <key>NSHighResolutionCapable</key><true/>
</dict></plist>
EOF
/usr/bin/codesign --force --sign - "$app"
