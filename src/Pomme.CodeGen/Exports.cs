// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Diagnostics;
using CppAst;

namespace Pomme.CodeGen;

internal sealed partial class GeneratorApp
{
    private readonly HashSet<string> _exports = new(StringComparer.Ordinal);

    private static string LibraryPath(string framework) => framework == "ObjCRuntime" ? "/usr/lib/libobjc.A.dylib" :
        $"/System/Library/Frameworks/{framework}.framework/{framework}";

    // A Mach-O linker spelling includes one leading underscore that dlsym does not.
    // The source name can resolve to a *different* function, notably in Security.
    private string? ExportName(CppElement item)
    {
#if CPPAST_DECLARATION_INFO
        var name = compilation.DeclarationInfo.GetValueOrDefault((ICppDeclaration)item).MangledName;
        if (string.IsNullOrEmpty(name) || !name.StartsWith('_') || name.Length == 1) return null;
        return name[1..];
#else
        return null;
#endif
    }

    private void ReadExports(CppElement[] declarations)
    {
        var start = new ProcessStartInfo("/usr/bin/ruby")
        {
            ArgumentList = { Path.Combine(AppContext.BaseDirectory, "sdk-exports.rb"), sdkRoot },
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        using var process = Process.Start(start)!;
        var read = process.StandardOutput.ReadToEndAsync();
        using (var input = process.StandardInput)
        {
            foreach (var group in declarations.Where(d => d is CppField or CppFunction).GroupBy(Framework))
            {
                var names = group.Select(ExportName).OfType<string>().Distinct(StringComparer.Ordinal);
                input.WriteLine($"{group.Key}\t{LibraryPath(group.Key!)}\t{string.Join('\t', names)}");
            }
        }
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException("Failed to read the SDK's arm64 export stubs.");
        foreach (var row in read.GetAwaiter().GetResult().Split('\n', StringSplitOptions.RemoveEmptyEntries))
            _exports.Add(row);
        if (_exports.Count == 0) throw new InvalidOperationException("No matching exports. Check SDKROOT and use -p:UseLocalCppAst=true.");
    }

    private bool TryExport(CppElement declaration, string name, out string export)
    {
        var framework = Framework(declaration);
        export = ExportName(declaration) ?? "";
        if (!_exports.Contains($"{framework}\t{export}"))
        {
            Skip(declaration, name, export.Length == 0 ? "no Mach-O linker name" : "not exported by arm64 macOS SDK stub");
            return false;
        }
        // 26.5 advertises this variable, but it is missing from the macOS 27.3 image.
        if (framework == "ParavirtualizedGraphics" && name == "ParavirtualizedGraphicsVersionNumber")
        {
            Skip(declaration, name, "absent at runtime on macOS 27.3");
            return false;
        }
        if (!export.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '$'))
            throw new InvalidOperationException($"Unexpected Mach-O export spelling: {export}");
        return true;
    }
}
