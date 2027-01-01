#!/bin/sh
# A small consumer must not pull in unrelated frameworks or NSString selectors.
set -eu
cd "$(dirname "$0")/.."
project=samples/HelloPomme
# Exercise source-based linking outside the default obj directory.
artifacts="$PWD/tmp/aot-artifacts"
dotnet publish "$project" -r osx-arm64 -c Release -p:StripSymbols=false --artifacts-path "$artifacts" -o tmp/aot
test ! -e tmp/aot/libPommeNative.dylib
tmp/aot/HelloPomme
nm -j tmp/aot/HelloPomme > tmp/aot/native-symbols.txt
grep -q '^_pomme_v1_msg_nint_nint_nuint$' tmp/aot/native-symbols.txt
if grep -Eq '^_pomme_v1_.*(MTL|CGRect|CATransform3D)' tmp/aot/native-symbols.txt; then
    echo "Unrelated native trampolines survived dead stripping" >&2
    exit 1
fi
echo "Linked protected entry points: $(grep -c '^_pomme_v1_' tmp/aot/native-symbols.txt)"
map="$artifacts/obj/HelloPomme/release_osx-arm64/native/HelloPomme.map.xml"
grep -q 'Pomme_Pomme_Foundation_NSString' "$map"
if grep -E 'Pomme_Pomme_(Metal|QuartzCore|CoreVideo|IOSurface|AppKit|Foundation_(NSURL|NSCalendar|NSString_Cache_Substring))' "$map"; then
    echo "Unexpected bindings in the NativeAOT map" >&2
    exit 1
fi
strings tmp/aot/HelloPomme > tmp/aot/strings.txt
grep -q 'initWithBytes:length:encoding:' tmp/aot/strings.txt
if grep -E 'substringWithRange:|newCommandQueue|dispatchThreadgroups:threadsPerThreadgroup:|MTLCreateSystemDefaultDevice' tmp/aot/strings.txt; then
    echo "Unreferenced native symbols or selectors survived trimming" >&2
    exit 1
fi
