#!/usr/bin/env bash
# Builds UxPlay inside MSYS2 (UCRT64) for the PadCast release bundle.
# Usage: build-uxplay.sh <git-ref-or-commit> <source-dir>
# Result: <source-dir>/build/uxplay.exe and <source-dir>/build/uxplay-commit.txt
set -euo pipefail

ref="$1"
src="$2"
patch_file="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/padcast-uxplay.patch"

rm -rf "$src"
git init -q "$src"
cd "$src"
git remote add origin https://github.com/FDH2/UxPlay
git fetch -q --depth 1 origin "$ref"
git checkout -q FETCH_HEAD
git rev-parse HEAD > uxplay-commit.txt
echo "UxPlay commit: $(cat uxplay-commit.txt)"

# PadCast's changes to UxPlay (see the patch for details):
# - unbuffered output, so status lines reach PadCast immediately
# - with -restrict, a client that sends no deviceID is refused too
# - allowed/blocked devices re-read from a file on every request (no restart to allow a device)
# - picture orientation that can change while mirroring (no reconnect to rotate or flip)
if ! git apply --whitespace=nowarn "$patch_file"; then
    echo "ERROR: the PadCast patch no longer applies to this UxPlay version. Update ci/padcast-uxplay.patch." >&2
    exit 1
fi
git diff > padcast.patch

cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build build
cp uxplay-commit.txt padcast.patch build/
test -f build/uxplay.exe
