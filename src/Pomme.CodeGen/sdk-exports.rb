# Copyright (c) Alexandre Mutel. All rights reserved.
# Licensed under the BSD-Clause 2 license.
require "yaml"
require "set"

# Read only the macOS ARM slices. Frameworks can expose symbols from a subframework
# or a library re-exported by a library they re-export. Follow install names, not basenames.
def entries(doc, section, key)
  Array(doc[section]).flat_map do |group|
    (group.fetch("targets") & ["arm64-macos", "arm64e-macos"]).empty? ? [] : Array(group[key])
  end
end

def read_stubs(sdk)
  root = File.join(sdk, "System/Library/Frameworks")
  # Expand the top level separately: some frameworks are symlinks into Cryptexes.
  paths = Dir[File.join(root, "*.framework")].flat_map { |f| Dir[File.join(f, "**/*.tbd")] }
  paths += Dir[File.join(sdk, "usr/lib/{*,system/*}.tbd")]
  libraries = {}
  paths.map { |p| File.realpath(p) }.uniq.sort.each do |path|
    File.read(path).split(/(?=^--- )/).each do |text|
      next if text.strip.empty?
      doc = YAML.safe_load(text)
      next unless doc && doc["tbd-version"] == 4
      symbols = ["exports", "reexports"].flat_map do |section|
        entries(doc, section, "symbols") + entries(doc, section, "weak-symbols")
      end
      # Some stubs embed a second document for a subframework with additional symbols.
      names, children = libraries[doc.fetch("install-name")] ||= [Set.new, Set.new]
      names.merge(symbols)
      children.merge(entries(doc, "reexported-libraries", "libraries"))
    end
  end
  libraries
end

def collect(libraries, name, exports, seen)
  return unless seen.add?(name) && libraries.key?(name)
  symbols, imports = libraries[name]
  symbols.each { |symbol| exports[symbol] ||= name }
  imports.each { |child| collect(libraries, child, exports, seen) }
end

def exports_for(sdk, libraries, path)
  stub = File.join(sdk, path.sub(/\.dylib$/, "") + ".tbd")
  return [nil, {}] unless File.file?(stub)
  install = YAML.safe_load(File.read(stub)).fetch("install-name")
  exports = {}
  collect(libraries, install, exports, Set.new)
  [install, exports]
end

# Only Clang declaration candidates are sent over stdin. No live queries in generation.
if $PROGRAM_NAME == __FILE__
  sdk = ARGV.fetch(0)
  libraries = read_stubs(sdk)
  abort "No macOS SDK stubs" if libraries.empty?
  STDIN.each_line do |row|
    framework, path, *symbols = row.chomp.split("\t")
    _, exports = exports_for(sdk, libraries, path)
    symbols.each { |symbol| puts "#{framework}\t#{symbol}" if exports.key?("_" + symbol) }
  end
end
