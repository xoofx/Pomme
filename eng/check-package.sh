#!/bin/sh
# Use a unique local version to prevent NuGet from reusing a previous test package.
set -eu
cd "$(dirname "$0")/.."
work=$(mktemp -d "${TMPDIR:-/tmp}/pomme-pack.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
version="0.0.1-test.$(basename "$work" | cut -d. -f2)"
(cd src && dotnet pack -c Release --no-build -p:MinVerVersionOverride="$version" -p:PackageOutputPath="$work/feed")
mkdir "$work/app"
cp eng/PackageProbe/Program.cs "$work/app/"
cat > "$work/app/Consumer.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <InvariantGlobalization>true</InvariantGlobalization>
    <RestoreAdditionalProjectSources>\$(MSBuildProjectDirectory)/../feed</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Pomme.Frameworks" Version="[$version]" />
    <PackageReference Include="Pomme.Matter" Version="[$version]" />
  </ItemGroup>
</Project>
EOF
cd "$work/app"
ulimit -c 0
dotnet publish -c Release -r osx-arm64 --no-self-contained -o "$work/jit"
test -f "$work/jit/libPommeNative.dylib"
"$work/jit/Consumer"
mv "$work/jit/libPommeNative.dylib" "$work/"
"$work/jit/Consumer" missing
dotnet publish -c Release -r osx-arm64 -p:PublishAot=true -o "$work/aot"
test ! -f "$work/aot/libPommeNative.dylib"
"$work/aot/Consumer"
