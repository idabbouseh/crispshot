#!/usr/bin/env bash
# Installs the Microsoft-built .NET 10 SDK into /opt/dotnet for Linux builds of this Windows app.
# Why not apt's dotnet-sdk: the Ubuntu source-built SDK has no WindowsDesktop (WPF/WinForms) targets.
# Why packages.microsoft.com: it is reachable from the cloud build container; the dot.net download hosts are not.
set -euo pipefail
DEST="${DOTNET_INSTALL_DIR:-/opt/dotnet}"
if [ -x "$DEST/dotnet" ] && "$DEST/dotnet" --list-sdks 2>/dev/null | grep -q '^10\.'; then
  echo "dotnet SDK already installed: $("$DEST/dotnet" --version)"; exit 0
fi
BASE=https://packages.microsoft.com/debian/12/prod
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT
curl -fsSL "$BASE/dists/bookworm/main/binary-amd64/Packages.gz" -o "$TMP/Packages.gz"
latest() {
  zcat "$TMP/Packages.gz" | awk -v p="$1" '/^Package: /{n=$2} /^Version: /{v=$2} /^Filename: /{ if (n==p) print v" "$2 }' \
    | sort -V | tail -1 | cut -d" " -f2
}
for pkg in dotnet-host dotnet-hostfxr-10.0 dotnet-runtime-10.0 dotnet-targeting-pack-10.0 \
           dotnet-apphost-pack-10.0 aspnetcore-runtime-10.0 aspnetcore-targeting-pack-10.0 dotnet-sdk-10.0; do
  f="$(latest "$pkg")"; [ -n "$f" ] || { echo "package not found: $pkg" >&2; exit 1; }
  echo "fetching $f"
  curl -fsSL "$BASE/$f" -o "$TMP/pkg.deb"
  dpkg-deb -x "$TMP/pkg.deb" "$TMP/root"
done
mkdir -p "$DEST"
cp -a "$TMP/root/usr/share/dotnet/." "$DEST/"
ln -sf "$DEST/dotnet" /usr/local/bin/dotnet
echo "installed dotnet SDK $("$DEST/dotnet" --version) to $DEST"
