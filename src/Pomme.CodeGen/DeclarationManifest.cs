// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using CppAst;

namespace Pomme.CodeGen;

internal sealed partial class GeneratorApp
{
    private readonly Dictionary<ICppDeclaration, string> _bound = new();

    private void Record(ICppDeclaration declaration, string managedName) => _bound[declaration] = managedName;

    private bool Unavailable(ICppDeclaration declaration) =>
        compilation.DeclarationInfo.GetValueOrDefault(declaration).IsUnavailable;

    private bool Optional(CppFunction function) =>
        compilation.DeclarationInfo.GetValueOrDefault(function).IsObjCOptional;

    // Key by Clang USR, never by C# spelling: categories, aliases and class/instance
    // methods can all produce names which would be ambiguous in a text comparison.
    public void WriteManifest(string path, string sdk, string target)
    {
        var entries = _bound.Select(pair => (Info: compilation.DeclarationInfo.GetValueOrDefault(pair.Key), pair.Value))
            .Where(x => !string.IsNullOrEmpty(x.Info.Usr) && !x.Info.IsUnavailable)
            .Select(x => $"{x.Info.Usr}\t{x.Value}").Distinct().Order(StringComparer.Ordinal);
        File.WriteAllLines(path, entries.Prepend($"#pomme-bindings-v1\t{sdk}\t{target}"));
    }
}
