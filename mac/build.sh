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
if [ -z "${SIGN_ID:-}" ]; then
    SIGN_ID=$(security find-identity -v -p codesigning | awk '/Apple Development|Developer ID/ {print $2; exit}')
fi
codesign --force --sign "${SIGN_ID:--}" "$APP"
codesign --verify --strict "$APP"
echo "OK $PWD/$APP"
