#!/bin/sh
# Intentionally throwing tests belong in separate processes, never the MSTest host.
set -eu
cd "$(dirname "$0")/.."

runtime=${1:-all}
if [ "$#" -gt 0 ]; then shift; fi
case "$runtime" in
    all|coreclr|aot) ;;
    *) echo "Usage: sh eng/check-exceptions.sh [all|coreclr|aot] [mode ...]" >&2; exit 2 ;;
esac
if [ "$(uname -s)" != Darwin ] || [ "$(uname -m)" != arm64 ]; then
    echo "UNSUPPORTED: exception probes require macOS arm64; no tests ran." >&2
    exit 2
fi

project=eng/ExceptionProbe/ExceptionProbe.csproj
output="$PWD/eng/ExceptionProbe/bin/exception-check"
mkdir -p "$output"
echo "Exception probes: macOS $(sw_vers -productVersion), $(uname -m), .NET $(dotnet --version)"
if sdk=$(xcrun --sdk macosx --show-sdk-version 2>/dev/null); then
    echo "Active macOS SDK: $sdk"
else
    echo "Active macOS SDK: unavailable (NativeAOT publish may fail)"
fi
echo "Only run against a build with protected Objective-C dispatch. Each mode is a new process."
# Do not leave core dumps behind after a failed containment test.
ulimit -c 0
xcrun --sdk macosx clang -target arm64-apple-macos26.0 -fobjc-exceptions -fno-objc-arc \
    -Wall -Werror -O2 -dynamiclib eng/ExceptionProbe/Fixture.m eng/ExceptionProbe/Foreign.cpp \
    -lc++ -framework Foundation -o "$output/libPommeFixture.dylib"
xcrun --sdk macosx clang -target arm64-apple-macos26.0 -fobjc-exceptions -fno-objc-arc \
    -Wall -Werror -O2 src/native/PommeException.m eng/exception-snapshot.m -framework Foundation -o "$output/snapshot"
"$output/snapshot"

failed=0
passed=0
run_modes()
{
    engine=$1
    shift
    # --list is managed-only. It is also the single source of truth for mode names.
    available=$("$@" --list)
    if [ -z "$available" ]; then
        echo "Exception probe returned an empty mode list." >&2
        return 2
    fi
    selected=${requested:-$available}
    for mode in $selected; do
        if ! printf '%s\n' "$available" | grep -Fxq -- "$mode"; then
            echo "Unknown exception probe mode: $mode" >&2
            return 2
        fi
    done
    for mode in $selected; do
        log="$output/$engine-$mode.log"
        echo "[$engine] $mode"
        status=0
        "$@" "$mode" >"$log" 2>&1 || status=$?
        cat "$log"
        if [ "$status" -eq 0 ] && grep -Fxq "PASS $mode" "$log"; then
            passed=$((passed + 1))
        else
            echo "FAILED [$engine] $mode (exit $status; log: $log)" >&2
            failed=$((failed + 1))
        fi
    done
}

requested="$*"
if [ "$runtime" = all ] || [ "$runtime" = coreclr ]; then
    dotnet build "$project" -c Release -r osx-arm64 -p:PublishAot=false -o "$output/coreclr"
    cp "$output/libPommeFixture.dylib" "$output/coreclr/"
    run_modes CoreCLR dotnet "$output/coreclr/ExceptionProbe.dll"
fi
if [ "$runtime" = all ] || [ "$runtime" = aot ]; then
    dotnet publish "$project" -c Release -r osx-arm64 -p:PublishAot=true -o "$output/aot"
    test ! -f "$output/aot/libPommeNative.dylib"
    cp "$output/libPommeFixture.dylib" "$output/aot/"
    run_modes NativeAOT "$output/aot/ExceptionProbe"
fi

echo "Exception probes: $passed passed, $failed failed; logs: $output"
test "$failed" -eq 0
