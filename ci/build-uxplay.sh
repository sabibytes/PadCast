#!/usr/bin/env bash
# Builds UxPlay inside MSYS2 (UCRT64) for the PadCast release bundle.
# Usage: build-uxplay.sh <git-ref-or-commit> <source-dir>
# Result: <source-dir>/build/uxplay.exe and <source-dir>/build/uxplay-commit.txt
set -euo pipefail

ref="$1"
src="$2"

rm -rf "$src"
git init -q "$src"
cd "$src"
git remote add origin https://github.com/FDH2/UxPlay
git fetch -q --depth 1 origin "$ref"
git checkout -q FETCH_HEAD
git rev-parse HEAD > uxplay-commit.txt
echo "UxPlay commit: $(cat uxplay-commit.txt)"

# PadCast patch: unbuffered stdout, so status lines reach the GUI immediately.
sed -i 's|^    std::vector<char> server_hw_addr;$|&\n    setvbuf(stdout, NULL, _IONBF, 0); /* PadCast: unbuffered output so the GUI sees log lines live */|' uxplay.cpp
if ! grep -q 'PadCast: unbuffered' uxplay.cpp; then
    echo "ERROR: the PadCast log patch no longer applies to this UxPlay version." >&2
    exit 1
fi
git diff > padcast.patch

cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=Release
cmake --build build
cp uxplay-commit.txt padcast.patch build/
test -f build/uxplay.exe
