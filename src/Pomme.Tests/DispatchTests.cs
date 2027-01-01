// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;

namespace Pomme.Tests;

[TestClass]
public sealed class DispatchTests
{
    [TestMethod]
    public void HeaderOnlyFrameworkHasLayoutsWithoutAnImageDependency()
    {
        Assert.AreEqual(40, Marshal.SizeOf<CoreAudioTypes.AudioStreamBasicDescription>());
        Assert.IsNull(typeof(CoreAudioTypes).GetNestedType("Native", BindingFlags.NonPublic));
    }

    [TestMethod]
    public void AppKitForwardsFrameworksAndNestedTypesToQuartzCore()
    {
        var quartz = typeof(QuartzCore).Assembly;
        Assert.AreEqual("Pomme.QuartzCore", quartz.GetName().Name);
        var dependencies = quartz.GetReferencedAssemblies().Select(a => a.Name!)
            .Where(name => name.StartsWith("Pomme", StringComparison.Ordinal)).ToArray();
        CollectionAssert.AreEquivalent(new[] { "Pomme", "Pomme.Metal" }, dependencies);
        var appKit = typeof(AppKit).Assembly;
        foreach (var framework in new[] { typeof(QuartzCore), typeof(CoreVideo), typeof(IOSurface) })
        {
            Assert.AreSame(quartz, framework.Assembly);
            Assert.AreSame(framework, appKit.GetType(framework.FullName!, throwOnError: true));
            foreach (var nested in framework.GetNestedTypes(BindingFlags.Public))
                Assert.AreSame(nested, appKit.GetType(nested.FullName!, throwOnError: true));
        }
    }

    [TestMethod]
    public void EveryImportedTrampolineExistsInTheNativeBridge()
    {
        // Inspect metadata without loading all the framework classes or invoking their initializers.
        Assembly[] assemblies =
        [
            typeof(Foundation).Assembly, typeof(Security).Assembly, typeof(Metal).Assembly, typeof(QuartzCore).Assembly, typeof(AppKit).Assembly,
            typeof(JavaScriptCore).Assembly, typeof(Matter).Assembly
        ];
        const string libraryName = "libPommeNative.dylib";
        var bridge = NativeLibrary.Load(libraryName, typeof(ObjCException).Assembly, null);
        try
        {
            foreach (var assembly in assemblies)
            {
                using var stream = File.OpenRead(assembly.Location);
                using var pe = new PEReader(stream);
                var metadata = pe.GetMetadataReader();
                var imports = 0;
                foreach (var methodHandle in metadata.MethodDefinitions)
                {
                    var method = metadata.GetMethodDefinition(methodHandle);
                    if ((method.Attributes & MethodAttributes.PinvokeImpl) == 0) continue;
                    var import = method.GetImport();
                    var symbol = metadata.GetString(import.Name);
                    var library = metadata.GetString(metadata.GetModuleReference(import.Module).Name);
                    Assert.IsFalse(symbol.StartsWith("objc_msgSend", StringComparison.Ordinal), symbol);
                    if (library != libraryName) continue;
                    Assert.IsTrue(NativeLibrary.TryGetExport(bridge, symbol, out _), symbol);
                    if (symbol.StartsWith("pomme_v1_msg_", StringComparison.Ordinal) ||
                        symbol.StartsWith("pomme_v1_call_", StringComparison.Ordinal)) imports++;
                }
                Assert.IsGreaterThan(0, imports, assembly.GetName().Name);
            }
        }
        finally
        {
            NativeLibrary.Free(bridge);
        }
    }
}
