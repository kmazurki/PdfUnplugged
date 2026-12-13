#!/bin/sh
# Copyright (c) 2026 Krzysztof Mazurkiewicz
# SPDX-License-Identifier: MIT
# Installs PDF Unplugged for the current user (no root needed):
#   ~/.local/opt/pdf-unplugged, a menu entry, an icon and the "pdf-unplugged" command.
# Pass --default to also make it the default PDF viewer.
set -e
SRC="$(cd "$(dirname "$0")" && pwd)"
DEST="$HOME/.local/opt/pdf-unplugged"
mkdir -p "$DEST" "$HOME/.local/bin" "$HOME/.local/share/applications" "$HOME/.local/share/icons/hicolor/256x256/apps"
cp -r "$SRC"/. "$DEST"/
chmod +x "$DEST/PdfUnplugged"
ln -sf "$DEST/PdfUnplugged" "$HOME/.local/bin/pdf-unplugged"
cp "$SRC/pdf-unplugged.png" "$HOME/.local/share/icons/hicolor/256x256/apps/pdf-unplugged.png"
# Exec= quoting per the Desktop Entry spec, so any path works (spaces, quotes, $, backslashes, %):
# inside "...", escape \ " ` $ with a backslash, then double every backslash (string escaping), and % becomes %%.
EXEC_PATH=$(printf '%s' "$DEST/PdfUnplugged" | sed -e 's/\\/\\\\\\\\/g' -e 's/["`$]/\\\\&/g' -e 's/%/%%/g')
while IFS= read -r line || [ -n "$line" ]; do
  case $line in
    Exec=*) printf 'Exec="%s" %%f\n' "$EXEC_PATH" ;;
    *) printf '%s\n' "$line" ;;
  esac
done < "$SRC/pdf-unplugged.desktop" > "$HOME/.local/share/applications/pdf-unplugged.desktop"
command -v update-desktop-database >/dev/null && update-desktop-database "$HOME/.local/share/applications" || true
if [ "$1" = "--default" ]; then xdg-mime default pdf-unplugged.desktop application/pdf; fi
echo "Installed. Start it from the menu or run: pdf-unplugged file.pdf"
for lib in libICE.so.6 libSM.so.6 libfontconfig.so.1; do
  ldconfig -p 2>/dev/null | grep -q "$lib" || echo "Note: $lib is missing — install your distro's libice6/libsm6/fontconfig packages."
done
command -v lp >/dev/null || echo "Note: printing needs CUPS (package cups / cups-client)."
