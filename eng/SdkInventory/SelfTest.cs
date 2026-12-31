using System.Text.Json;

namespace SdkInventory;

internal static class SelfTest
{
    public static async Task Run(Options options)
    {
        var root = Path.Combine(Path.GetTempPath(), "pomme sdk fixture " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Write("SDKSettings.json", """{"Version":"26.5","CanonicalName":"macosx26.5"}""");
            Write("usr/include/public.h", "int system_function(void);");
            Write("usr/include/c++/v1/vector", "// extensionless C++ header");
            Write("usr/include/module.modulemap", "// not a header");
            const string bundle = "System/Library/Frameworks/Widget.framework";
            Write(bundle + "/Versions/A/Headers/Widget.h", """
                #ifndef WIDGET_H
                #define WIDGET_H
                #define WIDGET_CONSTANT 42
                typedef enum WidgetKind { WidgetKindFirst, WidgetKindLast } WidgetKind;
                typedef struct WidgetPoint { int x; int y; } WidgetPoint;
                int widget_run(WidgetPoint point);
                @protocol WidgetProtocol
                - (int)read;
                @end
                __attribute__((objc_root_class))
                @interface Widget
                @property int value;
                @end
                #endif
                """);
            Write(bundle + "/Versions/A/Headers/Extra.h", "int widget_extra(void);");
            Write(bundle + "/Versions/A/PrivateHeaders/Secret.h", "int private_secret(void);");
            Write(bundle + "/Versions/A/Frameworks/Nested.framework/Headers/Nested.h", "int nested_function(void);");
            Write(bundle + "/Versions/Old/Headers/Old.h", "int obsolete_version(void);");
            Directory.CreateSymbolicLink(Path.Combine(root, bundle, "Versions/Current"), "A");
            Directory.CreateSymbolicLink(Path.Combine(root, bundle, "Headers"), "Versions/Current/Headers");
            Directory.CreateSymbolicLink(Path.Combine(root, bundle, "Frameworks"), "Versions/Current/Frameworks");
            Directory.CreateSymbolicLink(Path.Combine(root, bundle, "Versions/A/Headers/cycle"), ".");
            File.CreateSymbolicLink(Path.Combine(root, bundle, "Versions/A/Headers/ZAlias.h"), "Extra.h");
            Write("System/Library/Frameworks/SwiftOnly.framework/Modules/SwiftOnly.swiftmodule/arm64.swiftinterface", "// swift");
            Write("System/Library/PrivateFrameworks/Hidden.framework/Headers/Hidden.h", "int hidden(void);");

            var fixtureOptions = new Options { Sdk = root, Clang = options.Clang };
            fixtureOptions.Frameworks.AddRange(["Widget", "Nested", "SwiftOnly"]);
            var report = await Inventory.Create(fixtureOptions);
            Check(report.Frameworks.Count == 3, "public, nested and Swift-only framework discovery");
            var all = await Inventory.Create(new Options { Sdk = root, Clang = options.Clang, All = true });
            Check(all.Extractions.Count == 3, "--all includes nested and Swift-only bundles");
            Check(report.PublicHeaderCount == 5 && report.UsrIncludeHeaders.Count == 2, "header counts and alias deduplication");
            Check(report.Frameworks.Single(x => x.Name == "SwiftOnly").HasSwiftModule, "Swift module marker");
            var widget = report.Extractions.Single(x => x.Framework == bundle);
            Check(widget.Status == "extracted", "fixture Clang extraction: " + widget.Diagnostics);
            foreach (var name in new[] { "WidgetKind", "WidgetPoint", "widget_run", "widget_extra", "Widget", "WidgetProtocol", "value" })
                Check(widget.Symbols.Any(x => x.Name == name), $"fixture declaration {name}");
            Check(widget.Symbols.Select(x => x.Usr).Distinct().Count() == widget.Symbols.Count, "unique USRs");
            Check(widget.Symbols.All(x => x.Header.StartsWith(bundle + "/Headers/", StringComparison.Ordinal)), "owned source locations");
            Check(report.Extractions.Single(x => x.Framework.Contains("Nested.framework", StringComparison.Ordinal)).Status == "extracted",
                "nested framework extraction");
            Check(report.Extractions.Single(x => x.Framework.Contains("SwiftOnly.framework", StringComparison.Ordinal)).Status == "no-public-headers",
                "Swift-only extraction is explicitly unavailable");
            Check(Inventory.Serialize(report) == Inventory.Serialize(await Inventory.Create(fixtureOptions)), "byte-identical fixture rerun");

            var heading = $"#pomme-bindings-v1\t{report.SdkCanonicalName}\t{report.Target}";
            var symbols = report.Extractions.SelectMany(x => x.Symbols).ToArray();
            var manifest = symbols.Select(x => x.Usr + "\tWidget." + x.Name).Prepend(heading).ToArray();
            Check(Inventory.Compare(report, manifest).Count == 0, "matching manifest");
            var gaps = Inventory.Compare(report, manifest.SkipLast(1));
            Check(gaps.Count == 1 && gaps[0].EndsWith(symbols[^1].Usr, StringComparison.Ordinal), "missing declaration");
            await Throws(() => { Inventory.Compare(report, ["bad header"]); return Task.FromResult(report); }, "manifest mismatch");

            // Validate ownership filtering, duplicate USRs and ordinal ordering independently of Clang output ordering.
            var header = Path.Combine(root, bundle, "Headers/Extra.h");
            object Entry(string usr, string path) => new
            {
                accessLevel = "public",
                identifier = new { precise = usr, interfaceLanguage = "c" },
                names = new { title = usr },
                kind = new { identifier = "c.func" },
                declarationFragments = new[] { new { spelling = "int f(void);" } },
                location = new { uri = new Uri(path).AbsoluteUri, position = new { line = 0, character = 0 } }
            };
            using var graph = JsonDocument.Parse(JsonSerializer.Serialize(new
            {
                symbols = new[] { Entry("z", header), Entry("a", header), Entry("z", header),
                    Entry("physical", Path.Combine(root, bundle, "Versions/A/Headers/Extra.h")),
                    Entry("outside", Path.Combine(root, "usr/include/public.h")) }
            }));
            var parsed = Inventory.ReadSymbols(graph.RootElement, root, [bundle + "/Headers/Extra.h"]);
            Check(parsed.Symbols.Select(x => x.Usr).SequenceEqual(["a", "physical", "z"]) && parsed.Excluded == 1,
                "USR sorting, deduplication, physical source aliases and dependency exclusion");
            Check(parsed.Symbols.All(x => x.Line == 1 && x.Column == 1), "one-based source positions");

            Write("System/Library/Frameworks/Broken.framework/Headers/Broken.h", "#error intentional fixture failure");
            fixtureOptions.Frameworks.Add("Broken");
            var failed = await Inventory.Create(fixtureOptions);
            Check(failed.Extractions.Single(x => x.Framework.Contains("Broken.framework", StringComparison.Ordinal)) is
                { Status: "failed", Symbols.Count: 0, Diagnostics.Length: > 0 }, "Clang failure is not an empty inventory");
            Check(failed.Extractions.Single(x => x.Framework == bundle).Status == "extracted", "failure does not suppress other frameworks");
            Check(Inventory.Serialize(failed) == Inventory.Serialize(await Inventory.Create(fixtureOptions)), "deterministic failure diagnostics");
            fixtureOptions.Clang = Path.Combine(root, "missing-clang");
            Check((await Inventory.Create(fixtureOptions)).Extractions.All(x => x.Status == "failed"), "missing compiler is surfaced");
            fixtureOptions.Frameworks.Add("Typo");
            await Throws(() => Inventory.Create(fixtureOptions), "unknown framework selector");
            Directory.CreateSymbolicLink(Path.Combine(root, bundle, "Modules"), "missing-modules");
            await Throws(() => Inventory.Create(new Options { Sdk = root }), "broken public root symlink");
            File.Delete(Path.Combine(root, bundle, "Modules"));
            Directory.CreateSymbolicLink(Path.Combine(root, "usr/include/escape"), Path.GetTempPath());
            await Throws(() => Inventory.Create(new Options { Sdk = root }), "escaping SDK symlink");
            Console.WriteLine("PASS synthetic fixture: discovery, aliases/cycles, declarations, ownership, determinism and failures.");
        }
        finally
        {
            Directory.Delete(root, true);
        }

        if (options.Sdk is not null)
        {
            var realOptions = new Options { Sdk = options.Sdk, Clang = options.Clang, Target = options.Target, Language = options.Language };
            realOptions.Frameworks.Add("Metal");
            var report = await Inventory.Create(realOptions);
            Check(report.SdkVersion == "26.5", "real SDK version is 26.5");
            Check(report.Frameworks.Count > 100 && report.UsrIncludeHeaders.Count > 100, "real SDK breadth");
            Check(report.Frameworks.Any(x => x.Path.Contains(".framework/Frameworks/", StringComparison.Ordinal)), "real nested frameworks");
            Check(report.Frameworks.Any(x => x.HasSwiftModule && x.Headers.Count == 0), "real Swift-only frameworks");
            var metal = report.Extractions.Single();
            Check(metal.Status == "extracted", "Metal extraction: " + metal.Diagnostics);
            Check(metal.Symbols.Count > 100 && metal.Symbols.Any(x => x.Name == "MTLDevice"), "Metal declaration inventory");
            Check(Inventory.Serialize(report) == Inventory.Serialize(await Inventory.Create(realOptions)), "byte-identical real SDK rerun");
            Console.WriteLine($"PASS macOS {report.SdkVersion}: {report.Frameworks.Count} frameworks, {report.PublicHeaderCount} public header files " +
                              $"({report.UsrIncludeHeaders.Count} usr/include), {metal.Symbols.Count} Metal USRs; identical repeated output.");
        }

        void Write(string relative, string content)
        {
            var path = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private static void Check(bool success, string description)
    {
        if (!success) throw new InvalidOperationException("FAIL " + description);
    }

    private static async Task Throws(Func<Task<Report>> action, string description)
    {
        try { await action(); }
        catch (Exception error) when (error is IOException or ArgumentException) { return; }
        throw new InvalidOperationException("FAIL expected error: " + description);
    }
}
