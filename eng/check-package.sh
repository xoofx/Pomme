#!/bin/sh
# Use a unique local version to prevent NuGet from reusing a previous test package.
set -eu
cd "$(dirname "$0")/.."
work=$(mktemp -d "${TMPDIR:-/tmp}/pomme-pack.XXXXXXXX")
trap 'rm -rf "$work"' EXIT
version="0.0.1-test.$(basename "$work" | cut -d. -f2)"
(cd src && dotnet pack -c Release --no-build -p:MinVerVersionOverride="$version" -p:PackageOutputPath="$work/feed")
# Check what consumers actually receive, not just MSBuild properties.
python3 - "$work/feed" "$version" <<'PY'
import pathlib, re, sys, zipfile
import xml.etree.ElementTree as xml
feed, version = pathlib.Path(sys.argv[1]), sys.argv[2]
dependencies = {"Pomme": [], "Pomme.CoreServices": ["Pomme"], "Pomme.Metal": ["Pomme"],
                "Pomme.QuartzCore": ["Pomme.Metal"],
                "Pomme.AppKit": ["Pomme.CoreServices", "Pomme.QuartzCore"],
                "Pomme.Frameworks": ["Pomme.AppKit"], "Pomme.Matter": ["Pomme.CoreServices"]}
assert {path.name.removesuffix(f".{version}.nupkg") for path in feed.glob("*.nupkg")} == set(dependencies)
for name, required in dependencies.items():
    with zipfile.ZipFile(feed / f"{name}.{version}.snupkg") as symbols:
        assert symbols.getinfo(f"lib/net11.0/{name}.pdb").file_size > 0, name
    with zipfile.ZipFile(feed / f"{name}.{version}.nupkg") as package:
        if name == "Pomme":
            for asset in ("buildTransitive/Pomme.targets", "buildTransitive/osx-arm64/libPommeNative.a",
                          "runtimes/osx-arm64/native/libPommeNative.dylib"):
                assert package.getinfo(asset).file_size > 0, asset
        docs = xml.fromstring(package.read(f"lib/net11.0/{name}.xml"))
        assert docs.findtext("assembly/name") == name, name
        if name in ("Pomme", "Pomme.Metal"):
            member = "ObjCBlock.WithHandle" if name == "Pomme" else "MTLBuffer.AsSpan"
            assert any(member in node.get("name") and node.find("remarks") is not None
                       for node in docs.iter("member")), f"Missing {member} lifetime documentation"
        spec = xml.fromstring(package.read(f"{name}.nuspec"))
        refs = {item.get("id"): item.get("version") for item in spec.findall(".//{*}dependency")}
        expected = {dependency: f"[{version}]" for dependency in required}
        assert package.getinfo("Pomme.png").file_size > 0, name
        assert spec.findtext(".//{*}license") == "BSD-2-Clause", name
        assert refs == expected, (name, refs, expected)
        readme = package.read("readme.md").decode()
        assert "https://www.nuget.org/packages/Pomme/" in readme
        assert all(link.startswith("https://") for link in re.findall(r"\]\(([^)]+)\)", readme)), name
print("Verified XML documentation, README links and package version constraints.")
PY
# Two independent top-level packages must not silently resolve to a mixed runtime.
other="$version.2"
(cd src && dotnet pack Pomme -c Release --no-build -p:MinVerVersionOverride="$other" -p:PackageOutputPath="$work/feed" &&
    dotnet pack Pomme.CoreServices -c Release --no-build -p:MinVerVersionOverride="$other" -p:PackageOutputPath="$work/feed" &&
    dotnet pack Pomme.Matter -c Release --no-build -p:MinVerVersionOverride="$other" -p:PackageOutputPath="$work/feed")
# Compile the same source with the standalone presentation package and with the
# last AppKit package that defined these types. Run the old binary unmodified
# against the new AppKit dependency graph, not against its old dependencies.
mkdir "$work/presentation"
cp eng/PackageProbe/Presentation.cs "$work/presentation/Program.cs"
cat > "$work/presentation/Presentation.csproj" <<EOF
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
    <PackageReference Include="\$(Binding)" Version="[\$(BindingVersion)]" />
  </ItemGroup>
</Project>
EOF
(
    cd "$work/presentation"
    dotnet publish -c Release -p:Binding=Pomme.QuartzCore -p:BindingVersion="$version" -o "$work/quartz"
    test -f "$work/quartz/Pomme.QuartzCore.dll"
    test ! -f "$work/quartz/Pomme.AppKit.dll"
    test ! -f "$work/quartz/Pomme.Frameworks.dll"
    dotnet "$work/quartz/Presentation.dll"
    dotnet publish -c Release -r osx-arm64 -p:PublishAot=true -p:Binding=Pomme.QuartzCore -p:BindingVersion="$version" -o "$work/quartz-aot"
    test ! -f "$work/quartz-aot/libPommeNative.dylib"
    "$work/quartz-aot/Presentation"

    dotnet build -c Release -p:Binding=Pomme.AppKit -p:BindingVersion=0.2.0 -o "$work/legacy"
    test -f "$work/legacy/Pomme.AppKit.dll"
    test ! -f "$work/legacy/Pomme.QuartzCore.dll"
    grep -aq 'Pomme.AppKit' "$work/legacy/Presentation.dll"
    dotnet publish -c Release -r osx-arm64 --no-self-contained -p:Binding=Pomme.AppKit -p:BindingVersion="$version" -o "$work/forwarded"
    test -f "$work/forwarded/Pomme.AppKit.dll"
    test -f "$work/forwarded/Pomme.QuartzCore.dll"
    cp "$work/legacy/Presentation.dll" "$work/forwarded/"
    "$work/forwarded/Presentation"
    echo "Verified AppKit 0.2.0 binary forwarding."
)
mkdir "$work/app"
cp eng/PackageProbe/Program.cs "$work/app/"
cat > "$work/app/Consumer.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net11.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <MatterVersion>$version</MatterVersion>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
    <InvariantGlobalization>true</InvariantGlobalization>
    <RestoreAdditionalProjectSources>\$(MSBuildProjectDirectory)/../feed</RestoreAdditionalProjectSources>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Pomme.Frameworks" Version="[$version]" />
    <PackageReference Include="Pomme.Matter" Version="[\$(MatterVersion)]" />
  </ItemGroup>
</Project>
EOF
cd "$work/app"
ulimit -c 0
if dotnet restore --source "$work/feed" -p:MatterVersion="$other" > "$work/conflict.log" 2>&1; then
    echo "Mixed Pomme packages were accepted" >&2
    exit 1
fi
grep -Eq 'NU1107:.*Pomme|NU1608:.*Pomme' "$work/conflict.log" || { cat "$work/conflict.log"; exit 1; }
echo "Conflicting Pomme runtime requirements rejected."
dotnet publish -c Release -r osx-arm64 --no-self-contained -o "$work/jit"
test -f "$work/jit/libPommeNative.dylib"
"$work/jit/Consumer"
mv "$work/jit/libPommeNative.dylib" "$work/"
"$work/jit/Consumer" missing
dotnet publish -c Release -r osx-arm64 -p:PublishAot=true -o "$work/aot"
test ! -f "$work/aot/libPommeNative.dylib"
# Deploy the executable alone. Reject references to files outside the system.
mkdir "$work/standalone"
cp "$work/aot/Consumer" "$work/standalone/"
cd "$work/standalone"
otool -L ./Consumer > "$work/linked.txt"
awk 'NR > 1 && $1 !~ /^\/(System\/Library|usr\/lib)\// { print "Unexpected dependency:", $1; bad=1 }
     END { exit bad || NR < 2 }' "$work/linked.txt"
./Consumer
echo "Standalone NativeAOT consumer passed with macOS system libraries only."
