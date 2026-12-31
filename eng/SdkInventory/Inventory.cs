using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SdkInventory;

internal sealed record Framework(string Name, string Path, List<string> Headers, List<string> SwiftModuleFiles)
{
    public int PublicHeaderCount => Headers.Count;
    public bool HasSwiftModule => SwiftModuleFiles.Count != 0;
}

internal sealed record Symbol(string Usr, string Name, string Kind, string Language, string Declaration,
    string Header, int Line, int Column);
internal sealed record Extraction(string Framework, string Status, int? ExitCode, string Diagnostics,
    int ExcludedSymbolCount, List<Symbol> Symbols);
internal sealed record Report(int SchemaVersion, string Purpose, string SdkVersion, string SdkCanonicalName,
    string Target, string Language, string? ClangVersion, List<Framework> Frameworks,
    List<string> UsrIncludeHeaders, List<Extraction> Extractions)
{
    public int PublicHeaderCount => Frameworks.Sum(x => x.PublicHeaderCount) + UsrIncludeHeaders.Count;
}

internal static class Inventory
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string Serialize(Report report) => JsonSerializer.Serialize(report, JsonOptions) + "\n";

    public static async Task<Report> Create(Options options)
    {
        var sdk = PhysicalPath(options.Sdk ?? throw new ArgumentException("--sdk is required."));
        using var settings = JsonDocument.Parse(File.ReadAllText(Path.Combine(sdk, "SDKSettings.json")));
        var version = settings.RootElement.GetProperty("Version").GetString()!;
        var canonicalName = settings.RootElement.GetProperty("CanonicalName").GetString()!;
        var frameworks = ScanFrameworks(sdk);
        var includeRoot = Path.Combine(sdk, "usr/include");
        if (!Directory.Exists(includeRoot)) throw new IOException("SDK usr/include directory is missing.");
        var includes = Files(sdk, includeRoot).Where(IsHeader).Select(x => Relative(sdk, x)).ToList();
        var selected = options.All ? frameworks : options.Frameworks.Distinct(StringComparer.Ordinal).Select(selector =>
        {
            var matches = frameworks.Where(x => x.Name == selector || x.Path == selector).ToList();
            return matches.Count == 1 ? matches[0] :
                throw new ArgumentException($"Framework '{selector}' matched {matches.Count} bundles; use its SDK-relative path.");
        }).DistinctBy(x => x.Path).OrderBy(x => x.Path, StringComparer.Ordinal).ToList();

        string? clangVersion = null;
        var extractions = new List<Extraction>();
        if (selected.Count > 0)
        {
            var probe = await Run(options.Clang, ["--version"], options.TimeoutSeconds);
            clangVersion = Normalize(probe.Output + probe.Error, sdk, null).Trim();
            foreach (var framework in selected)
            {
                extractions.Add(probe.ExitCode == 0
                    ? await Extract(sdk, framework, options)
                    : new Extraction(framework.Path, "failed", probe.ExitCode, clangVersion, 0, []));
            }
        }

        return new Report(1, "Independent SDK declaration inventory; not binding coverage.",
            version, canonicalName, options.Target, options.Language, clangVersion, frameworks, includes, extractions);
    }

    internal static List<string> Compare(Report inventory, IEnumerable<string> manifest)
    {
        using var rows = manifest.GetEnumerator();
        if (!rows.MoveNext() || rows.Current != $"#pomme-bindings-v1\t{inventory.SdkCanonicalName}\t{inventory.Target}")
            throw new ArgumentException("Expected a Pomme binding manifest for the same SDK and target.");

        var emitted = new HashSet<string>(StringComparer.Ordinal);
        while (rows.MoveNext())
        {
            var row = rows.Current.Split('\t');
            if (row.Length != 2 || row.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Expected a Clang USR and a managed member name per row.");
            emitted.Add(row[0]);
        }

        var gaps = new List<string>();
        foreach (var group in inventory.Extractions)
        {
            if (group.Status != "extracted") continue;
            var missing = group.Symbols.Where(s => !emitted.Contains(s.Usr)).ToArray();
            Console.WriteLine($"{group.Framework}: {group.Symbols.Count - missing.Length}/{group.Symbols.Count} USRs matched");
            foreach (var symbol in missing)
                gaps.Add($"{symbol.Header}:{symbol.Line}\t{symbol.Kind}\t{symbol.Usr}");
        }
        return gaps;
    }

    internal static List<Framework> ScanFrameworks(string sdk)
    {
        var root = Path.Combine(sdk, "System/Library/Frameworks");
        if (!Directory.Exists(root)) throw new IOException("SDK public Frameworks directory is missing.");
        var frameworks = new List<Framework>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Visit(root);
        return frameworks.OrderBy(x => x.Path, StringComparer.Ordinal).ToList();

        void Visit(string container)
        {
            if (!ExistsDirectory(container)) return;
            foreach (var bundle in Directory.EnumerateDirectories(container, "*.framework").Order(StringComparer.Ordinal))
            {
                var physical = Inside(sdk, bundle);
                if (!seen.Add(physical)) continue;
                var headers = Files(sdk, PublicPart(bundle, "Headers")).Where(IsHeader).Select(x => Relative(sdk, x)).ToList();
                var swift = Files(sdk, PublicPart(bundle, "Modules"))
                    .Where(x => x.EndsWith(".swiftinterface", StringComparison.Ordinal) ||
                                x.EndsWith(".swiftmodule", StringComparison.Ordinal))
                    .Select(x => Relative(sdk, x)).ToList();
                frameworks.Add(new Framework(Path.GetFileNameWithoutExtension(bundle), Relative(sdk, bundle), headers, swift));
                Visit(PublicPart(bundle, "Frameworks"));
            }
        }
    }

    // Prefer the bundle's public aliases, never enumerate all historical Versions.
    private static string PublicPart(string bundle, string part)
    {
        var alias = Path.Combine(bundle, part);
        return ExistsDirectory(alias) ? alias : Path.Combine(bundle, "Versions/Current", part);
    }

    private static bool ExistsDirectory(string path)
    {
        if (Directory.Exists(path)) return true;
        if (File.Exists(path) || new DirectoryInfo(path).LinkTarget is not null)
            throw new IOException($"Expected an accessible SDK directory: {path}");
        return false;
    }

    private static bool IsHeader(string path)
        => Path.GetExtension(path) is ".h" or ".hh" or ".hpp" or ".hxx" or ".inc" or "";

    internal static List<string> Files(string sdk, string root)
    {
        var files = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (ExistsDirectory(root)) Visit(root);
        return files.Order(StringComparer.Ordinal).ToList();

        void Visit(string path)
        {
            var physical = Inside(sdk, path);
            if (!seen.Add(physical)) return; // Version aliases and symlink cycles are not extra files.
            if (Directory.Exists(path))
            {
                foreach (var child in Directory.EnumerateFileSystemEntries(path).Order(StringComparer.Ordinal))
                    Visit(child);
            }
            else if (File.Exists(path)) files.Add(path);
            else throw new IOException($"Broken SDK entry: {Relative(sdk, path)}");
        }
    }

    internal static string PhysicalPath(string path) => Resolve(Path.GetFullPath(path), 0);

    private static string Resolve(string path, int links)
    {
        if (links > 64) throw new IOException($"SDK symlink cycle: {path}");
        var parent = Path.GetDirectoryName(path);
        if (parent is null) return path;
        var resolved = Path.Combine(Resolve(parent, links), Path.GetFileName(path));
        FileSystemInfo entry = Directory.Exists(resolved) ? new DirectoryInfo(resolved) : new FileInfo(resolved);
        if (entry.LinkTarget is null) return resolved;
        // ResolveLinkTarget follows the final link, but its result can still contain linked parents (Versions/Current).
        var target = entry.ResolveLinkTarget(true)?.FullName ?? throw new IOException($"Unresolvable SDK link: {path}");
        return Resolve(target, links + 1);
    }

    private static string Inside(string sdk, string path)
    {
        var physical = PhysicalPath(path);
        if (physical != sdk && !physical.StartsWith(sdk + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException($"SDK link escapes its root: {Relative(sdk, path)}");
        return physical;
    }

    private static string Relative(string sdk, string path) => Path.GetRelativePath(sdk, path).Replace('\\', '/');

    private static async Task<Extraction> Extract(string sdk, Framework framework, Options options)
    {
        if (framework.Headers.Count == 0)
            return new Extraction(framework.Path, "no-public-headers", null, "No Clang input; Swift declarations are not extracted.", 0, []);

        var temp = Path.Combine(Path.GetTempPath(), "pomme-sdk-inventory-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var output = Path.Combine(temp, "symbols.json");
            var arguments = new List<string>
            {
                "-extract-api", "-x", options.Language, "-target", options.Target,
                "-isysroot", sdk, "-fblocks", "-o", output
            };
            if (options.Language.StartsWith("objective-c", StringComparison.Ordinal)) arguments.Add("-fobjc-arc");
            // Nested frameworks need their containing Frameworks search paths as well.
            for (var parent = Path.GetDirectoryName(Path.Combine(sdk, framework.Path)); parent is not null && parent != sdk;
                 parent = Path.GetDirectoryName(parent))
            {
                if (Path.GetFileName(parent) == "Frameworks") arguments.AddRange(["-F", parent]);
            }
            arguments.AddRange(framework.Headers.Select(x => Path.Combine(sdk, x)));
            // Avoid command-line length limits; Clang parses these as individual literal arguments.
            var response = Path.Combine(temp, "arguments.rsp");
            await File.WriteAllLinesAsync(response, arguments.Select(x => "\"" + x.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""));
            var run = await Run(options.Clang, ["@" + response], options.TimeoutSeconds);
            var diagnostics = Normalize(run.Output + run.Error, sdk, temp).Trim();
            if (run.ExitCode != 0)
                return new Extraction(framework.Path, "failed", run.ExitCode, diagnostics, 0, []);

            using var graph = JsonDocument.Parse(await File.ReadAllTextAsync(output));
            var (symbols, excluded) = ReadSymbols(graph.RootElement, sdk, framework.Headers);
            return new Extraction(framework.Path, symbols.Count == 0 ? "empty" : "extracted", 0,
                diagnostics, excluded, symbols);
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidOperationException or KeyNotFoundException or UriFormatException)
        {
            return new Extraction(framework.Path, "failed", null, Normalize(error.Message, sdk, temp), 0, []);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
    }

    internal static (List<Symbol> Symbols, int Excluded) ReadSymbols(JsonElement graph, string sdk, List<string> headers)
    {
        var owners = headers.ToDictionary(x => PhysicalPath(Path.Combine(sdk, x)), x => x, StringComparer.Ordinal);
        var symbols = new List<Symbol>();
        var excluded = 0;
        foreach (var symbol in graph.GetProperty("symbols").EnumerateArray())
        {
            if (!symbol.TryGetProperty("location", out var location) ||
                !Uri.TryCreate(location.GetProperty("uri").GetString(), UriKind.Absolute, out var uri) || !uri.IsFile ||
                !owners.TryGetValue(PhysicalPath(uri.LocalPath), out var header) ||
                symbol.GetProperty("accessLevel").GetString() != "public")
            {
                excluded++;
                continue;
            }
            var identifier = symbol.GetProperty("identifier");
            var usr = identifier.GetProperty("precise").GetString();
            if (string.IsNullOrEmpty(usr)) throw new JsonException("Symbol has no USR.");
            var position = location.GetProperty("position");
            symbols.Add(new Symbol(usr, symbol.GetProperty("names").GetProperty("title").GetString()!,
                symbol.GetProperty("kind").GetProperty("identifier").GetString()!,
                identifier.GetProperty("interfaceLanguage").GetString()!,
                string.Concat(symbol.GetProperty("declarationFragments").EnumerateArray().Select(x => x.GetProperty("spelling").GetString())),
                header, position.GetProperty("line").GetInt32() + 1, position.GetProperty("character").GetInt32() + 1));
        }
        // A USR is the comparison key. For repeated declarations retain the first source location.
        return (symbols.OrderBy(x => x.Usr, StringComparer.Ordinal).ThenBy(x => x.Header, StringComparer.Ordinal)
            .ThenBy(x => x.Line).ThenBy(x => x.Column).ThenBy(x => x.Declaration, StringComparer.Ordinal)
            .DistinctBy(x => x.Usr).ToList(), excluded);
    }

    private static string Normalize(string text, string sdk, string? temp)
    {
        if (temp is not null) text = text.Replace(temp, "<work>", StringComparison.Ordinal);
        return text.Replace(sdk, "<sdk>", StringComparison.Ordinal).Replace("\r\n", "\n");
    }

    private sealed record ProcessResult(int ExitCode, string Output, string Error);

    private static async Task<ProcessResult> Run(string executable, IEnumerable<string> arguments, int timeoutSeconds)
    {
        try
        {
            var info = new ProcessStartInfo(executable) { RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var argument in arguments) info.ArgumentList.Add(argument);
            // Ambient developer include flags must not silently change the inventory.
            foreach (var variable in new[] { "CPATH", "C_INCLUDE_PATH", "CPLUS_INCLUDE_PATH", "OBJC_INCLUDE_PATH", "SDKROOT", "MACOSX_DEPLOYMENT_TARGET" })
                info.Environment.Remove(variable);
            info.Environment["LC_ALL"] = "C";
            using var process = Process.Start(info) ?? throw new IOException($"Could not start {executable}.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                return new ProcessResult(process.ExitCode, await stdout, await stderr);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                return new ProcessResult(-1, await stdout, (await stderr) + $"\nClang timed out after {timeoutSeconds} seconds.");
            }
        }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException)
        {
            return new ProcessResult(-1, "", error.Message);
        }
    }
}
