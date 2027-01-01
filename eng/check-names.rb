# Copyright (c) Alexandre Mutel. All rights reserved.
# Licensed under the BSD-Clause 2 license.
require "tmpdir"

# A released name keeps its native call (doc/versioning.md). Package validation compares only the
# managed signatures, so it does not see a member that now sends another selector. This compares
# the generated bindings with those of the last release. They are in git, so it needs no SDK.
abort "usage: ruby eng/check-names.rb [RELEASE-TAG] [GENERATED]" if ARGV.length > 2
Dir.chdir(File.join(__dir__, ".."))
# Without the tag of this commit: a release is compared with the one before it.
release = ARGV[0] || `git tag --merged HEAD --no-contains HEAD --sort=-v:refname`.lines.map(&:chomp).grep(/\A\d+\.\d+\.\d+\z/).first
abort "No release tag. Fetch the tags and the history." unless release

CALL = /ObjCRuntime\.(Selector|Export|GetClass|GetProtocol)\(ref [\w.]+, Native\.Library, "([^"]+)"/

# Each public member with its parameter types, and the selector, export, class or protocol behind it.
def native_names(generated)
  names = {}
  Dir[File.join(generated, "*/*.gen.cs")].sort.each do |file|
    framework = File.basename(file, ".gen.cs")
    type = member = nil
    File.foreach(file) do |line|
      case line
      when /\A    public .*\bstruct (\w+)/ then type, member = $1, nil
      when /\A    }/ then type = member = nil
      when /\A\s+public [^"]*? (\w+)(?:\(([^()"]*)\))? =>/
        types = $2&.split(", ")&.map { |parameter| parameter.rpartition(" ").first }
        member = [framework, type, $1].compact.join(".") + (types ? "(#{types.join(", ")})" : "")
      end
      line.scan(CALL) do |kind, native|
        abort "#{file}: no public member for #{native}" unless member
        abort "#{file}: #{member} has two native names" if (names[member] ||= [kind, native]) != [kind, native]
      end
    end
  end
  abort "No generated names in #{generated}" if names.empty?
  names
end

Dir.mktmpdir do |folder|
  system("git archive #{release} src/generated | tar -x -C '#{folder}'") or abort "Cannot read #{release}."
  released = native_names(File.join(folder, "src/generated"))
  current = native_names(ARGV[1] || "src/generated")
  moved = released.select { |member, native| current.fetch(member, native) != native }
  moved.each { |member, native| warn "#{member} was #{native.last} in #{release} and is now #{current[member].last}." }
  abort "Released names with another native call: #{moved.size}. Keep them in the generator, and give the new call a name of its own." if moved.any?
  kept = released.count { |member, _| current.key?(member) }
  puts "#{kept} of #{released.size} names of #{release} keep their native call. New names: #{current.size - kept}."
end
