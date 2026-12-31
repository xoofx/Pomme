#!/bin/sh
set -eu
cd "$(dirname "$0")/.."
project=eng/DispatchBench
dotnet build "$project" -c Release
DOTNET_TieredCompilation=0 dotnet "$project/bin/Release/net11.0/DispatchBench.dll"
dotnet publish "$project" -r osx-arm64 -c Release -p:PublishAot=true -o tmp/bench-aot
test ! -f tmp/bench-aot/libPommeNative.dylib
tmp/bench-aot/DispatchBench
wc -c src/Pomme/obj/Release/native/osx-arm64/libPommeNative.* tmp/bench-aot/DispatchBench
