#!/bin/sh
# Build the bridge once for the runtime package. Never ship SDK headers or require
# a native compiler on the consumer's machine for a CoreCLR deployment.
set -eu
out=$1
mkdir -p "$out"
out=$(cd "$out" && pwd)
cd "$(dirname "$0")"
compile() {
    # The bridge itself uses only long-standing Foundation APIs. Match .NET 11's
    # NativeAOT linker baseline; the bindings still require macOS 26 at runtime.
    xcrun --sdk macosx clang -target arm64-apple-macos14.0 -O2 -Wall -Werror \
        -fobjc-exceptions -fno-objc-arc -fvisibility=hidden -I. "$@"
}
compile -c PommeException.m -o "$out/Exception.o"
compile -c ../generated/Dispatch.gen.m -o "$out/Dispatch.o"
compile -dynamiclib -Wl,-install_name,@rpath/libPommeNative.dylib \
    "$out/Dispatch.o" "$out/Exception.o" -framework Foundation -o "$out/libPommeNative.dylib"
xcrun libtool -static -o "$out/libPommeNative.a" "$out/Dispatch.o" "$out/Exception.o"
