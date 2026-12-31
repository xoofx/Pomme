# Copyright (c) Alexandre Mutel. All rights reserved.
# Licensed under the BSD-Clause 2 license.
require "fiddle"
require_relative "../src/Pomme.CodeGen/sdk-exports"

abort "usage: ruby eng/check-exports.rb SDK GENERATED REPORT.tsv" unless ARGV.length == 3
sdk, generated, report = ARGV
libraries = read_stubs(sdk)
abort "No macOS SDK stubs" if libraries.empty?
counts = Hash.new(0)
handles = []
File.open(report, "w") do |out|
  out.puts "framework\tdeclaration\tsymbol\tsdk\tlive\tprovider"
  Dir[File.join(generated, "*/*.gen.cs")].sort.each do |file|
    text = File.read(file)
    name = File.basename(file, ".gen.cs")
    symbols = text.scan(/ObjCRuntime\.Export\(ref Cache_(\w+)\.Value, Native\.Library, "([\w$]+)"\)/)
    abort "unrecognized export in #{file}" if symbols.size != text.scan("ObjCRuntime.Export(").size
    next if symbols.empty?
    path = text[/internal const string \w+LibraryName = "([^"]+)";/, 1]
    abort "invalid framework path #{path}" unless path == "/usr/lib/libobjc.A.dylib" ||
      path == "/System/Library/Frameworks/#{name}.framework/#{name}"
    install, exports = exports_for(sdk, libraries, path)
    begin
      library = Fiddle::Handle.new(path, Fiddle::RTLD_LAZY)
      handles << library
    rescue Fiddle::DLError
      library = nil
    end
    symbols.each do |declaration_name, symbol|
      provider = exports["_" + symbol]
      declaration = !provider ? "missing" : (provider == install ? "direct" : "reexport")
      begin
        live = library && library[symbol] ? "found" : "no-library"
      rescue Fiddle::DLError
        live = "missing"
      end
      counts[[declaration, live]] += 1
      out.puts [name, declaration_name, symbol, declaration, live, provider].join("\t")
    end
  end
end
abort "No generated exports" if counts.empty?
counts.sort.each { |(sdk, live), count| puts "SDK #{sdk}, runtime #{live}: #{count}" }
exit 1 if counts.keys.any? { |sdk, status| sdk == "missing" || status != "found" }