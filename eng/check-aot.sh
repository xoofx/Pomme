#!/bin/sh
# A small consumer must not pull in unrelated frameworks or NSString selectors.
set -eu
cd "$(dirname "$0")/.."
project=samples/HelloPomme
dotnet publish "$project" -r osx-arm64 -c Release -o tmp/aot
tmp/aot/HelloPomme
map="$project/obj/Release/net11.0/osx-arm64/native/HelloPomme.map.xml"
grep -q 'Pomme_Pomme_Foundation_NSString' "$map"
if grep -E 'Pomme_Pomme_(Metal|AppKit|Foundation_(NSURL|NSCalendar|NSString_Cache_Substring))' "$map"; then
    echo "Unexpected bindings in the NativeAOT map" >&2
    exit 1
fi
strings tmp/aot/HelloPomme > tmp/aot/strings.txt
grep -q 'initWithBytes:length:encoding:' tmp/aot/strings.txt
if grep -E 'substringWithRange:|newCommandQueue|dispatchThreadgroups:threadsPerThreadgroup:|MTLCreateSystemDefaultDevice' tmp/aot/strings.txt; then
    echo "Unreferenced native symbols or selectors survived trimming" >&2
    exit 1
fi
