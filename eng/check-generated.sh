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
    dotnet run -c Release --project Pomme.CodeGen --no-build -- "$work/second" "$work/second.tsv"
)
diff -qr src/generated "$work/first"
diff -qr "$work/first" "$work/second"
cmp "$work/first.tsv" "$work/second.tsv"
echo "Verified reproducible SDK bindings and declaration identities."
