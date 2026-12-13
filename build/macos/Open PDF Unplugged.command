#!/bin/bash
# Copyright (c) 2026 Krzysztof Mazurkiewicz
# SPDX-License-Identifier: MIT
# First-run helper for PDF Unplugged (not from the App Store, not notarised).
# It removes the "downloaded from the internet" flag and signs the app locally (ad-hoc),
# which Apple Silicon Macs require before they will run any program. Nothing is sent anywhere.
cd "$(dirname "$0")" || exit 1
APP="PDF Unplugged.app"
if [ -d "/Applications/$APP" ] && [ ! -d "$APP" ]; then APP="/Applications/$APP"; fi
xattr -dr com.apple.quarantine "$APP" 2>/dev/null
codesign --force --deep --sign - "$APP" && echo "Signed locally: $APP"
open "$APP"
