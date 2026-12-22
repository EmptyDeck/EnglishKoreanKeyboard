#!/bin/sh
# Build dist/AutoHangulEnglish.app. SIGN_ID overrides the signing identity ("-" = ad hoc).
set -eu
cd "$(dirname "$0")"
swift build -c release --product AutoHangulEnglish
APP=dist/AutoHangulEnglish.app
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources/model"
cp "$(swift build -c release --show-bin-path)/AutoHangulEnglish" "$APP/Contents/MacOS/"
cp ../model/ko_words.tsv ../model/en_words.tsv ../model/model.json "$APP/Contents/Resources/model/"
cp Info.plist "$APP/Contents/Info.plist"
cp ../assets/menubar.png ../assets/menubar@2x.png ../assets/menubar-paused.png ../assets/menubar-paused@2x.png "$APP/Contents/Resources/"
ICONSET=dist/AppIcon.iconset
rm -rf "$ICONSET"
mkdir -p "$ICONSET"
for size in 16 32 128 256 512; do
    sips -z $size $size ../assets/icon-mac-1024.png --out "$ICONSET/icon_${size}x${size}.png" >/dev/null
    sips -z $((size * 2)) $((size * 2)) ../assets/icon-mac-1024.png --out "$ICONSET/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"
if [ -z "${SIGN_ID:-}" ]; then
    SIGN_ID=$(security find-identity -v -p codesigning | awk '/Apple Development|Developer ID/ {print $2; exit}')
fi
codesign --force --sign "${SIGN_ID:--}" "$APP"
codesign --verify --strict "$APP"
echo "OK $PWD/$APP"
