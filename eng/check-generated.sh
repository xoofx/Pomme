#!/bin/sh
# Use published packages, not sibling checkouts. Never overwrite the checked-in bindings.
set -eu
cd "$(dirname "$0")/.."
SDKROOT=${SDKROOT:-$(xcrun --sdk macosx26.5 --show-sdk-path)}
export SDKROOT
work=$(mktemp -d "${TMPDIR:-/tmp}/pomme-generation.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
dotnet run -c Release --project eng/SdkInventory -- --self-test --sdk "$SDKROOT"
(
    cd src
    dotnet run -c Release --project Pomme.CodeGen -- "$work/first" "$work/first.tsv"
    # Ambient include paths and deployment settings must not affect the import.
    CPATH="$work" C_INCLUDE_PATH="$work" MACOSX_DEPLOYMENT_TARGET=14.0 LC_ALL=C \
        dotnet run -c Release --project Pomme.CodeGen --no-build -- "$work/second" "$work/second.tsv"
)
diff -qr src/generated "$work/first"
diff -qr "$work/first" "$work/second"
cmp "$work/first.tsv" "$work/second.tsv"
echo "Verified reproducible SDK bindings and declaration identities."
if ! ruby eng/check-exports.rb "$SDKROOT" "$work/first" "$work/exports.tsv"; then
    if [ -f "$work/exports.tsv" ]; then
        awk -F '\t' 'NR == 1 || $4 == "missing" || $5 != "found"' "$work/exports.tsv" | head -40
    fi
    exit 1
fi
