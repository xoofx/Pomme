#!/bin/sh
# "all" requires a live graphical session and a Metal GPU. Never count a skip as a pass.
set -eu
cd "$(dirname "$0")/.."
mode=${1:-all}
case "$mode" in
    cpu|gpu|all) ;;
    *) echo "Usage: sh eng/check-samples.sh [cpu|gpu|all]" >&2; exit 2 ;;
esac
ulimit -c 0
echo "Samples: macOS $(sw_vers -productVersion), $(uname -m), SDK $(xcrun --show-sdk-version), .NET $(dotnet --version)"

run_sample() {
    sample=$1
    shift
    echo "CoreCLR: $sample $*"
    dotnet run -c Release --project "samples/$sample" -p:PublishAot=false -- "$@"
    echo "NativeAOT: $sample $*"
    out="tmp/samples/$sample"
    dotnet publish -c Release -r osx-arm64 -p:PublishAot=true "samples/$sample" -o "$out"
    test ! -f "$out/libPommeNative.dylib"
    "$out/$sample" "$@"
}

for sample in HelloPomme FoundationJson OperationQueue ScriptHost; do
    run_sample "$sample"
done
if [ "$mode" = cpu ]; then
    echo "CPU only: building MetalCompute, Solstice and MetalWindows without running GPU or window checks."
    dotnet build -c Release samples/MetalCompute
    dotnet build -c Release samples/Solstice
    dotnet build -c Release samples/MetalWindows
    exit 0
fi
run_sample MetalCompute
run_sample Solstice --render
if [ "$mode" = all ]; then
    dotnet run -c Release --no-build --project samples/Solstice -- --check
    tmp/samples/Solstice/Solstice --check
    run_sample MetalWindows --check
else
    echo "GPU mode: no window check requested."
fi
