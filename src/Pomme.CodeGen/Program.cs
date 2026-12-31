// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using CppAst;
using Pomme.CodeGen;

if (args.Length is < 1 or > 2)
{
    Console.Error.WriteLine("Usage: Pomme.CodeGen <output directory> [symbol manifest.tsv] (SDKROOT required)");
    return 2;
}

if (!GeneratorApp.HasDeclarationInfo)
{
    Console.Error.WriteLine("Regeneration requires -p:UseLocalCppAst=true until CppAst ships declaration metadata and linker names.");
    return 2;
}

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
foreach (var variable in new[] { "CPATH", "C_INCLUDE_PATH", "CPLUS_INCLUDE_PATH", "OBJC_INCLUDE_PATH", "MACOSX_DEPLOYMENT_TARGET" })
    Environment.SetEnvironmentVariable(variable, null);
var sdk = Environment.GetEnvironmentVariable("SDKROOT") ?? throw new ArgumentException("Set SDKROOT to the macOS SDK directory.");
if (Directory.Exists(args[0]) && Directory.EnumerateFileSystemEntries(args[0]).Any())
    throw new ArgumentException("Generate into a new or empty directory and compare before replacing the bindings.");
const string target = "arm64-apple-macos26.0";
var clang = Xcrun("clang", "-print-resource-dir");
var options = new CppParserOptions
{
    ParserKind = CppParserKind.ObjC,
    ParseMacros = false,
#if CPPAST_DECLARATION_INFO
    ParseDeclarationInfo = true,
#endif
    ParseSystemIncludes = true,
    ParseComments = false,
    AdditionalArguments =
    {
        "--target=" + target, "-fblocks", "-isysroot", sdk,
        "-resource-dir", clang,
    },
};

var imports = new List<string> { "#import <objc/runtime.h>" };
var frameworks = Path.Combine(sdk, "System", "Library", "Frameworks");
foreach (var bundle in Directory.EnumerateDirectories(frameworks, "*.framework").Order(StringComparer.Ordinal))
{
    var name = Path.GetFileNameWithoutExtension(bundle);
    // These require isolated translation units: DriverKit is C++, Kerberos conflicts with
    // GSS, Tk needs X11 includes, and CoreHaptics references an unavailable AVAudioSession.
    if (name is "DriverKit" or "Kerberos" or "Tk" or "CoreHaptics") continue;
    if (File.Exists(Path.Combine(bundle, "Headers", name + ".h")))
        imports.Add($"#import <{name}/{name}.h>");
}
Console.WriteLine($"Parsing {imports.Count - 1} framework umbrellas and the Objective-C runtime.");
var compilation = CppParser.Parse(string.Join('\n', imports), options);
if (compilation.HasErrors)
{
    foreach (var error in compilation.Diagnostics.Messages.Where(m => m.Type == CppLogMessageType.Error))
        Console.Error.WriteLine(error);
    return 1;
}

var generator = new GeneratorApp(compilation, sdk);
generator.Run(args[0]);
if (args.Length == 2)
{
    using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(sdk, "SDKSettings.json")));
    generator.WriteManifest(args[1], settings.RootElement.GetProperty("CanonicalName").GetString()!, target);
}
return 0;

static string Xcrun(params string[] args)
{
    var start = new ProcessStartInfo("xcrun") { RedirectStandardOutput = true };
    foreach (var arg in args) start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEnd().Trim();
    process.WaitForExit();
    if (process.ExitCode != 0 || !Directory.Exists(output))
        throw new InvalidOperationException($"xcrun {string.Join(' ', args)} failed to locate a directory.");
    return output;
}
