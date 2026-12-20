#!/usr/bin/env bash
# Baut Mouse Scan für macOS und erzeugt mit Velopack je Prozessor (Apple Silicon / Intel):
#   MouseScan-osx-arm64-Setup.pkg      → für Endnutzer: Doppelklick, Installer führt durch
#   MouseScan-osx-arm64-Portable.zip   → ohne Installer (App in den Programme-Ordner ziehen)
#   releases.osx-arm64.json, *.nupkg   → Update-Feed (wird an das GitHub Release gehängt)
# (dasselbe mit osx-x64 für Intel-Macs)
#
# Läuft nur auf macOS (sips, iconutil, codesign). Aufruf:
#   ./build/pack-mac.sh <version> [repoUrl] ["osx-arm64 osx-x64"]
# Ergebnis: artifacts/releases-mac
#
# Signatur: Ohne Apple-Developer-Zertifikat wird ad hoc signiert – macOS warnt beim ersten Öffnen
# („Apple konnte nicht überprüfen …“). Optional (Umgebungsvariablen, in GitHub als Secrets):
#   MAC_SIGN_P12 (Zertifikat als Base64), MAC_SIGN_PASSWORD
# Mit einem gleichbleibenden Zertifikat – auch einem selbst erstellten – behält macOS die Berechtigungen
# („Bedienungshilfen“, „Eingabeüberwachung“) über Updates hinweg. Ad hoc signiert müssen sie nach jedem Update
# neu erteilt werden.
set -euo pipefail

VERSION="${1:?Version fehlt, z. B. 0.3.0}"
REPO_URL="${2:-}"
RIDS="${3:-osx-arm64 osx-x64}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
OUT="${OUTPUT_DIR:-$ROOT/artifacts/releases-mac}"
WORK="$ROOT/artifacts/mac"
rm -rf "$WORK"
mkdir -p "$WORK" "$OUT"

echo "Mouse Scan $VERSION für macOS ($RIDS)"
dotnet tool restore

# --- Symbol (.icns) aus der großen PNG-Fassung
ICONSET="$WORK/mousescan.iconset"
mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  sips -z $s $s assets/mousescan-1024.png --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  d=$((s * 2))
  sips -z $d $d assets/mousescan-1024.png --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$WORK/mousescan.icns"

# --- Signatur: eigenes Zertifikat (falls hinterlegt) oder ad hoc
IDENTITY="-"
if [ -n "${MAC_SIGN_P12:-}" ]; then
  KEYCHAIN="$WORK/sign.keychain-db"
  KC_PASS="$(uuidgen)"
  echo "$MAC_SIGN_P12" | base64 --decode > "$WORK/sign.p12"
  security create-keychain -p "$KC_PASS" "$KEYCHAIN"
  security set-keychain-settings -lut 3600 "$KEYCHAIN"
  security unlock-keychain -p "$KC_PASS" "$KEYCHAIN"
  security import "$WORK/sign.p12" -k "$KEYCHAIN" -P "${MAC_SIGN_PASSWORD:-}" -T /usr/bin/codesign
  security set-key-partition-list -S apple-tool:,apple: -s -k "$KC_PASS" "$KEYCHAIN" >/dev/null
  security list-keychains -d user -s "$KEYCHAIN" $(security list-keychains -d user | tr -d '"')
  rm -f "$WORK/sign.p12"
  # Über den Fingerabdruck – so geht auch ein selbst erstelltes (nicht von Apple beglaubigtes) Zertifikat.
  IDENTITY="$(security find-identity -p codesigning "$KEYCHAIN" | awk '/\)/ {print $2; exit}')"
  [ -n "$IDENTITY" ] || { echo "Kein Signatur-Zertifikat in MAC_SIGN_P12 gefunden"; exit 1; }
  echo "Signiere mit Zertifikat $IDENTITY"
fi

for RID in $RIDS; do
  PUB="$WORK/publish-$RID"
  BUNDLE="$WORK/bundle-$RID"
  echo "--- $RID"
  dotnet publish src/MouseScan.Mac -c Release -r "$RID" --self-contained -o "$PUB" \
    -p:Version="$VERSION" -p:UpdateRepoUrl="$REPO_URL"

  # Vorige Version laden (für kleine Delta-Updates) – beim ersten Mac-Release gibt es noch keine.
  if [ -n "$REPO_URL" ] && [ -n "${GH_TOKEN:-}" ]; then
    dotnet vpk download github --repoUrl "$REPO_URL" --token "$GH_TOKEN" --channel "$RID" --outputDir "$OUT" || true
  fi

  # .app bauen, signieren, dann Installer und Update-Pakete daraus
  dotnet vpk bundle --packId MouseScan --packVersion "$VERSION" --packDir "$PUB" --mainExe MouseScan \
    --packTitle "Mouse Scan" --packAuthors "Mouse Scan Contributors" --icon "$WORK/mousescan.icns" \
    --bundleId app.mousescan --runtime "$RID" --channel "$RID" --outputDir "$BUNDLE"
  APP="$(find "$BUNDLE" -maxdepth 1 -name '*.app' | head -n 1)"
  [ -n "$APP" ] || { echo "Kein .app-Bundle erzeugt"; exit 1; }

  # Info.plist: kein Dock-Symbol (Mouse Scan lebt in der Leiste und der Menüleiste), Version, Mindest-macOS
  PL="$APP/Contents/Info.plist"
  /usr/libexec/PlistBuddy -c "Add :LSUIElement bool true" "$PL" 2>/dev/null || /usr/libexec/PlistBuddy -c "Set :LSUIElement true" "$PL"
  /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$PL"
  /usr/libexec/PlistBuddy -c "Add :LSMinimumSystemVersion string 12.0" "$PL" 2>/dev/null || true
  /usr/libexec/PlistBuddy -c "Add :NSHumanReadableCopyright string Mouse Scan Contributors" "$PL" 2>/dev/null || true

  # Installer und Update-Pakete. Velopack signiert selbst (mit den für .NET nötigen Entitlements);
  # ohne Zertifikat ad hoc. Klappt das nicht, ohne Signatur – die Prüfung unten zeigt das an.
  PACK=(--packId MouseScan --packVersion "$VERSION" --packDir "$APP" --mainExe MouseScan
    --packTitle "Mouse Scan" --packAuthors "Mouse Scan Contributors" --icon "$WORK/mousescan.icns"
    --runtime "$RID" --channel "$RID" --outputDir "$OUT")
  if [ "$IDENTITY" != "-" ]; then
    dotnet vpk pack "${PACK[@]}" --signAppIdentity "$IDENTITY" --keychain "$KEYCHAIN"
  elif ! dotnet vpk pack "${PACK[@]}" --signAppIdentity "-"; then
    echo "Hinweis: Ad-hoc-Signatur über Velopack nicht möglich – packe ohne"
    dotnet vpk pack "${PACK[@]}"
  fi
done

# Die Signatur im fertigen Paket prüfen (nur Anzeige)
for z in "$OUT"/*-Portable.zip; do
  [ -f "$z" ] || continue
  t="$WORK/check-$(basename "$z" .zip)"
  mkdir -p "$t" && ditto -x -k "$z" "$t"
  for a in "$t"/*.app; do
    codesign -dv "$a" 2>&1 | grep -E "Signature|Identifier|flags" || true
    if codesign --verify --deep --strict --verbose=2 "$a"; then echo "Signatur gültig: $(basename "$z")"
    else echo "::warning::Signatur in $(basename "$z") ist nicht gültig – der Installer (.pkg) funktioniert, die Portable-ZIP meldet macOS evtl. als beschädigt"; fi
  done
done

echo "Fertig: $OUT"
ls -la "$OUT"
