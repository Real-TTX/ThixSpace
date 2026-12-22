#!/bin/sh
# Packs a published macOS build into ThixSpace.app, a zip (for the update of installed versions) and a disk image
# (for the first installation: drag ThixSpace into "Programme").
#
#   scripts/package-macos.sh <publish folder> <rid: osx-arm64|osx-x64> <version> <build number> <output folder>
#
# Runs on macOS (iconutil, codesign, ditto, hdiutil). The app has a window; its Dock and menu bar icons follow "Anwendung ins Tray
# minimieren" (TrayBehavior: no LSUIElement here – the setting decides at start).
# Without an Apple Developer ID the app is signed ad hoc (needed on Apple Silicon); Gatekeeper then asks once
# (right click > Öffnen, or System Settings > Privacy & Security). Analysing protected folders (Desktop, Documents,
# Downloads, other volumes) asks for access once; "Festplattenvollzugriff" lets ThixSpace read everything.
set -eu

publish="$1"
rid="$2"
version="$3"
build="$4"
out="$5"

root="$(cd "$(dirname "$0")/.." && pwd)"
arch="${rid#osx-}"
major=$(sed -n 's:.*<ThixSpaceMajor>\(.*\)</ThixSpaceMajor>.*:\1:p' "$root/Directory.Build.props")
minor=$(sed -n 's:.*<ThixSpaceMinor>\(.*\)</ThixSpaceMinor>.*:\1:p' "$root/Directory.Build.props")
work="$(mktemp -d)"
app="$work/ThixSpace.app"

mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$out"
cp -R "$publish/." "$app/Contents/MacOS/"
chmod +x "$app/Contents/MacOS/ThixSpace"

# App icon from the rendered branding (tools/render-icons.js): the macOS variant keeps Apple's margin around the tile.
iconset="$work/ThixSpace.iconset"
mkdir -p "$iconset"
for size in 16 32 128 256 512; do
  cp "$root/branding/png/thixspace-mac-${size}.png" "$iconset/icon_${size}x${size}.png"
  double=$((size * 2))
  cp "$root/branding/png/thixspace-mac-${double}.png" "$iconset/icon_${size}x${size}@2x.png"
done
iconutil -c icns "$iconset" -o "$app/Contents/Resources/ThixSpace.icns"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleIdentifier</key>
  <string>info.schmoldt.thixspace</string>
  <key>CFBundleName</key>
  <string>ThixSpace</string>
  <key>CFBundleDisplayName</key>
  <string>ThixSpace</string>
  <key>CFBundleExecutable</key>
  <string>ThixSpace</string>
  <key>CFBundleIconFile</key>
  <string>ThixSpace</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleShortVersionString</key>
  <string>${major}.${minor}.${build}</string>
  <key>CFBundleVersion</key>
  <string>${build}</string>
  <key>CFBundleGetInfoString</key>
  <string>ThixSpace ${version}</string>
  <key>NSHumanReadableCopyright</key>
  <string>© Matthias Schmoldt</string>
  <key>LSMinimumSystemVersion</key>
  <string>13.0</string>
  <key>LSApplicationCategoryType</key>
  <string>public.app-category.utilities</string>
  <key>NSHighResolutionCapable</key>
  <true/>
  <key>CFBundleDevelopmentRegion</key>
  <string>de</string>
  <key>NSDesktopFolderUsageDescription</key>
  <string>ThixSpace zeigt, wie viel Platz die Dateien auf deinem Schreibtisch belegen.</string>
  <key>NSDocumentsFolderUsageDescription</key>
  <string>ThixSpace zeigt, wie viel Platz deine Dokumente belegen.</string>
  <key>NSDownloadsFolderUsageDescription</key>
  <string>ThixSpace zeigt, wie viel Platz deine Downloads belegen.</string>
  <key>NSRemovableVolumesUsageDescription</key>
  <string>ThixSpace analysiert auf Wunsch auch externe Laufwerke.</string>
  <key>NSNetworkVolumesUsageDescription</key>
  <string>ThixSpace analysiert auf Wunsch Netzwerkfreigaben (SMB).</string>
</dict>
</plist>
PLIST

# A UUID of its own, before signing: with the one of every .NET program macOS takes the app for another one and never asks for "Lokales Netzwerk" (Apple TN3179).
perl "$root/scripts/macho-uuid.pl" "$app/Contents/MacOS/ThixSpace" "info.schmoldt.thixspace/$rid"

# Ad-hoc signature: Apple Silicon runs only signed code. A Developer ID signature + notarization can replace it later.
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"

# Update package (MacAppBundle unpacks it with ditto) and disk image for the first installation.
ditto -c -k --keepParent "$app" "$out/ThixSpace-macOS-${arch}.zip"

dmg_root="$work/dmg"
mkdir -p "$dmg_root"
cp -R "$app" "$dmg_root/"
ln -s /Applications "$dmg_root/Programme"
hdiutil create -volname "ThixSpace" -srcfolder "$dmg_root" -ov -format UDZO "$out/ThixSpace-macOS-${arch}.dmg" >/dev/null

rm -rf "$work"
ls -l "$out"
