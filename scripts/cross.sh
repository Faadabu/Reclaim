#!/usr/bin/env bash
# Linux x86-64. Blood generates the Windows runtime and application IR.
# Clang emits COFF and Zig supplies the import libraries and CRT.
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
(cd engine && BLOOD_CPU=generic blood build --target x86_64-pc-windows-msvc --emit ir -o "$work/ir")
printf 'LIBRARY api-ms-win-core-synch-l1-2-0.dll\nEXPORTS\nWaitOnAddress\nWakeByAddressSingle\nWakeByAddressAll\n' >"$work/sync.def"
lld-link-19 /lib /def:"$work/sync.def" /machine:x64 /out:"$work/sync.lib"
(cd "$work/ir" && printf '%s\0' *.ll | xargs -0 -P4 -n1 clang-19 -c -O2 --target=x86_64-w64-windows-gnu -ffunction-sections -fdata-sections -Wno-override-module)
zig cc -target x86_64-windows-gnu -O2 -s "$work"/ir/*.o "$work/sync.lib" -o build/Reclaim.Engine.exe -lkernel32 -ladvapi32 -lws2_32 -lshell32 -lbcrypt -luserenv -lole32
