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

# NO_MARCH_NATIVE: UxPlay otherwise compiles its core for the CPU of the machine that builds it
# (-march=native). The CI server's CPU has instructions (e.g. AVX-512) many PCs lack, and UxPlay then
# crashes with "illegal instruction" (0xC000001D) a few seconds after the iPad starts sending sound.
cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=Release -DNO_MARCH_NATIVE=ON | tee cmake.log
if grep -q "Using CFLAGS with  -march=native" cmake.log; then
    echo "ERROR: UxPlay would be built for this machine's CPU only (-march=native)." >&2
    exit 1
fi
cmake --build build
cp uxplay-commit.txt padcast.patch build/
test -f build/uxplay.exe
# Built for any x64 CPU, our own binary has no AVX/AVX2/AVX-512 instructions (ymm/zmm/k registers).
# 0.4.1-0.5.1 had AVX-512 ones and crashed on CPUs without it.
if objdump -d build/uxplay.exe | grep -qE '%(ymm|zmm)[0-9]|%k[0-7]\b'; then
    echo "ERROR: uxplay.exe contains instructions not every x64 CPU has:" >&2
    objdump -d build/uxplay.exe | grep -E '%(ymm|zmm)[0-9]|%k[0-7]\b' | head -5 >&2
    exit 1
fi
