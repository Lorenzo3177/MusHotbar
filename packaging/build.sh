#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
version='1.2.1~linux2'
name="mushotbar_1.2.1-linux.2_amd64"
mkdir -p dist
root="$(mktemp -d "$PWD/dist/package.XXXXXXXX")"
app="$root/opt/mushotbar"
doc="$root/usr/share/doc/mushotbar"
mkdir -p "$app" "$root/DEBIAN" "$root/usr/bin" "$doc"
dotnet publish MusHotbar.csproj -c Release -r linux-x64 --self-contained true -p:DebugType=None -o "$app"
cc -O2 -Wall -Wextra -Werror Platform/x11.c -o "$app/mushotbar-x11" -lXext -lX11 -lm
ln -s /opt/mushotbar/MusHotbar "$root/usr/bin/mushotbar"
install -Dm644 MusHotbar.png "$root/usr/share/icons/hicolor/256x256/apps/mushotbar.png"
install -Dm644 packaging/mushotbar.desktop "$root/usr/share/applications/mushotbar.desktop"
desktop-file-validate "$root/usr/share/applications/mushotbar.desktop"
python3 packaging/notices.py "$app" > "$doc/copyright"
cp "$doc/copyright" dist/THIRD-PARTY-NOTICES.txt
chmod 755 "$root" "$app/MusHotbar"
cat > "$root/DEBIAN/control" <<EOF
Package: mushotbar
Version: $version
Architecture: amd64
Maintainer: Lorenzo3177 <152016961+Lorenzo3177@users.noreply.github.com>
Section: sound
Priority: optional
Installed-Size: $(du -sk "$root" | cut -f1)
Depends: libc6 (>= 2.35), libgcc-s1, libstdc++6, libssl3 | libssl3t64, libicu70 | libicu74 | libicu76 | libicu78, libgssapi-krb5-2, zlib1g, libx11-6, libxext6, libxrender1, libxrandr2, libxi6, libxcursor1, libice6, libsm6, libfontconfig1, libfreetype6, libglib2.0-0 | libglib2.0-0t64, libdbus-1-3, pulseaudio-utils, libsecret-tools, xdg-utils, ca-certificates
Recommends: gnome-keyring, fonts-dejavu-core
Homepage: https://github.com/Lorenzo3177/MusHotbar/tree/Linux-port
Description: Music capsule for Xfce on X11
 MPRIS controls, reactive audio visualization and optional Spotify library.
EOF
dpkg-deb --root-owner-group -Zxz -z4 --build "$root" "dist/$name.deb"
cd dist
sha256sum "$name.deb" THIRD-PARTY-NOTICES.txt > SHA256SUMS.txt
