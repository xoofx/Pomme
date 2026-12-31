using System.Text.Json;
using SdkInventory;

try
{
    var options = Options.Parse(args);
    if (options.Help)
    {
        Console.WriteLine("""
            SDK inventory (not binding coverage)
            --sdk PATH --output FILE [--all | --framework NAME_OR_SDK_RELATIVE_PATH ...]
            [--clang PATH] [--target TRIPLE] [--language objective-c-header]
            [--timeout-seconds 120] [--bindings MANIFEST.tsv]
            --self-test [--sdk PATH] [--clang PATH]
            See eng/SdkInventory/README.md for scope and limitations.
            """);
        return 0;
    }

    if (options.SelfTest)
    {
        await SelfTest.Run(options);
        return 0;
    }

    if (options.Sdk is null || options.Output is null)
        throw new ArgumentException("--sdk and --output are required.");

    var inventory = await Inventory.Create(options);
    var output = Path.GetFullPath(options.Output);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);
    await File.WriteAllTextAsync(output, Inventory.Serialize(inventory));
    Console.WriteLine($"{inventory.Frameworks.Count} frameworks; {inventory.PublicHeaderCount} public header files; " +
                      $"{inventory.Extractions.Sum(x => x.Symbols.Count)} selected-framework USRs. Not binding coverage.");
    foreach (var extraction in inventory.Extractions)
        Console.WriteLine($"{extraction.Framework}: {extraction.Status} ({extraction.Symbols.Count} USRs)");
    var failed = inventory.Extractions.Any(x => x.Status is "failed" or "empty");
    if (options.Bindings != null)
    {
        if (inventory.Extractions.Count == 0 || options.Language != "objective-c-header")
            throw new ArgumentException("--bindings requires selected frameworks in objective-c-header mode.");
        var gaps = Inventory.Compare(inventory, File.ReadLines(options.Bindings));
        await File.WriteAllLinesAsync(output + ".unmatched.tsv", gaps);
        Console.WriteLine($"{gaps.Count} unmatched declarations. This checks identity, not signature correctness or runtime behavior.");
        if (inventory.Extractions.Any(x => x.Status != "extracted")) failed = true;
        if (!failed && gaps.Count > 0) return 2;
    }
    return failed ? 1 : 0;
}
catch (Exception error) when (error is not OutOfMemoryException)
{
    Console.Error.WriteLine($"sdk-inventory: {error.Message}");
    return 1;
}

namespace SdkInventory
{
    internal sealed class Options
    {
        public string? Sdk { get; set; }
        public string? Output { get; set; }
        public string? Bindings { get; set; }
        public string Clang { get; set; } = "/usr/bin/clang";
        public string Target { get; set; } = "arm64-apple-macos26.5";
        public string Language { get; set; } = "objective-c-header";
        public int TimeoutSeconds { get; set; } = 120;
        public List<string> Frameworks { get; } = [];
        public bool All { get; set; }
        public bool SelfTest { get; set; }
        public bool Help { get; set; }

        public static Options Parse(string[] args)
        {
            var result = new Options();
            for (var i = 0; i < args.Length; i++)
            {
                var argument = args[i];
                if (argument == "--all") { result.All = true; continue; }
                if (argument == "--help") { result.Help = true; continue; }
                if (argument == "--self-test") { result.SelfTest = true; continue; }
                if (++i == args.Length) throw new ArgumentException($"Missing value for {argument}.");
                var value = args[i];
                switch (argument)
                {
                    case "--sdk": result.Sdk = value; break;
                    case "--output": result.Output = value; break;
                    case "--bindings": result.Bindings = value; break;
                    case "--clang": result.Clang = value; break;
                    case "--target": result.Target = value; break;
                    case "--language": result.Language = value; break;
                    case "--timeout-seconds": result.TimeoutSeconds = int.Parse(value); break;
                    case "--framework": result.Frameworks.Add(value); break;
                    default: throw new ArgumentException($"Unknown option: {argument}");
                }
            }
            if (result.All && result.Frameworks.Count != 0)
                throw new ArgumentException("Choose either --all or explicit --framework names.");
            if (result.TimeoutSeconds < 1 || result.TimeoutSeconds > 3600)
                throw new ArgumentException("--timeout-seconds must be between 1 and 3600.");
            if (result.Language is not ("objective-c-header" or "objective-c++-header" or "c-header" or "c++-header"))
                throw new ArgumentException("Unsupported --language.");
            return result;
        }
    }
}
