// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using System.Text;
using CppAst;

namespace Pomme.CodeGen;

internal sealed partial class GeneratorApp
{
    // One entry point per native prototype, not per selector. Keep aggregates distinct:
    // on arm64 a homogeneous floating-point aggregate is not an integer of the same size.
    private readonly Dictionary<string, CppType> _declarations = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, string> _nativeCalls = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SortedDictionary<string, string>> _managedCalls = new();
    private readonly HashSet<string> _nativeRecords = [];
    private readonly Dictionary<string, string[]> _prototypes = new(StringComparer.Ordinal);
    private readonly StringBuilder _records = new();

    private static readonly Dictionary<string, string> NativeScalars = new()
    {
        ["void"] = "void", ["bool"] = "_Bool", ["byte"] = "uint8_t", ["sbyte"] = "int8_t",
        ["short"] = "int16_t", ["ushort"] = "uint16_t", ["int"] = "int32_t", ["uint"] = "uint32_t",
        ["long"] = "int64_t", ["ulong"] = "uint64_t", ["nint"] = "intptr_t", ["nuint"] = "uintptr_t",
        ["float"] = "float", ["double"] = "double", ["void*"] = "void *"
    };

    private string Canonical(string type)
    {
        if (type.EndsWith('*')) return "void*";
        if (NativeScalars.ContainsKey(type)) return type;
        if (type is "ObjCRuntime.ObjCObject" or "ObjCRuntime.ObjCClass" or "ObjCRuntime.ObjCProtocol" or "ObjCRuntime.ObjCSelector")
            return "nint";
        return _declarations.GetValueOrDefault(type) switch
        {
            CppTypedef => "void*", // Only opaque reference typedefs enter the generated type table.
            CppEnum e => Integer(e.IntegerType)!,
            CppClass { ClassKind: CppClassKind.Struct } => type,
            CppClass { IsObjCType: true } => "nint",
            _ => throw new InvalidOperationException($"Unknown native ABI type: {type}")
        };
    }

    private static string Token(string type) => type == "void*" ? "ptr" : type.Replace('.', '_');

    private string NativeType(string type)
    {
        if (NativeScalars.TryGetValue(type, out var scalar)) return scalar;

        var name = "Pomme_" + Token(type);
        if (!_nativeRecords.Add(type)) return name;
        var record = (CppClass)_declarations[type];
        var fields = new StringBuilder();
        var checks = new StringBuilder();
        if (PackedFloat3(record))
        {
            fields.AppendLine("    float elements[3];");
        }
        else
        {
            foreach (var field in record.Fields)
            {
                var array = Unwrap(field.Type) as CppArrayType;
                var fieldType = Map(array?.ElementType ?? field.Type)!;
                var native = NativeType(Canonical(fieldType));
                var suffix = array == null ? "" : $"[{array.Size}]";
                fields.AppendLine($"    {native} f_{field.Name}{suffix};");
                checks.AppendLine($"_Static_assert(offsetof({name}, f_{field.Name}) == {field.Offset}, \"{name}.{field.Name}\");");
            }
        }

        // Recreate Clang's field types, not opaque byte blobs. Compile-time checks reject
        // layouts that the native compiler cannot reproduce from the selected SDK.
        _records.AppendLine($"#pragma pack(push, {record.AlignOf})");
        _records.AppendLine("typedef struct {");
        _records.Append(fields);
        _records.AppendLine($"}} {name};");
        _records.AppendLine("#pragma pack(pop)");
        _records.AppendLine($"_Static_assert(sizeof({name}) == {record.SizeOf} && _Alignof({name}) == {record.AlignOf}, \"{name}\");");
        _records.Append(checks);
        return name;
    }

    private static string CallContainer(string partition) => partition.Replace(".", "") + "Dispatch";

    private string Dispatch(string partition, string operation, string? target, List<string> signature, List<string> args, bool instanceResult)
    {
        var message = target == null;
        var result = signature[^1];
        // instancetype is an object pointer even when its managed spelling is a local class name.
        if (instanceResult) signature[^1] = "ObjCRuntime.ObjCObject";
        var canonical = signature.Select(Canonical).ToArray();
        var returnType = canonical[^1];
        var method = (message ? "msg_" : "call_") + string.Join("_", canonical.Select(Token));
        // Reject symbol collisions even across different assemblies. A mismatched native
        // prototype is memory corruption, not an ordinary managed overload resolution error.
        if (!_prototypes.TryAdd(method, canonical) && !_prototypes[method].SequenceEqual(canonical))
            throw new InvalidOperationException($"Conflicting native prototypes for {method}.");
        if (!_managedCalls.TryGetValue(partition, out var methods))
            _managedCalls.Add(partition, methods = new(StringComparer.Ordinal));

        if (!methods.ContainsKey(method))
        {
            var parameters = canonical[..^1];
            methods.Add(method, ManagedTrampoline(method, parameters, returnType, message));
            if (!_nativeCalls.ContainsKey(method))
                _nativeCalls.Add(method, NativeTrampoline(method, parameters, returnType, message));
        }

        for (int i = 0; i < args.Count; i++)
        {
            if (signature[i] == canonical[i]) continue;
            if (canonical[i] == "nint") args[i] += ".Handle";
            else if (canonical[i] != "void*") args[i] = $"({canonical[i]}){args[i]}";
        }
        if (!message)
        {
            args.Insert(0, target!);
            args.Add($"\"{operation}\"");
        }
        var call = $"{CallContainer(partition)}.{method}({string.Join(", ", args)})";
        if (result == returnType) return call;
        return returnType == "nint" ? $"new {result}({call})" : $"({result}){call}";
    }

    private static string ManagedTrampoline(string method, string[] parameters, string result, bool message)
    {
        var signature = parameters.Select((t, i) => $"{t} a{i}").ToList();
        var args = parameters.Select((_, i) => $"a{i}").ToList();
        if (!message)
        {
            signature.Insert(0, "nint target");
            args.Insert(0, "target");
        }
        var managed = string.Join(", ", message ? signature : signature.Append("string operation"));
        var body = new StringBuilder();
        if (result != "void")
        {
            signature.Add($"{result}* result");
            args.Add("&result");
            body.AppendLine($"        {result} result;");
        }
        body.AppendLine($"        var error = pomme_v1_{method}({string.Join(", ", args)});");
        var fail = message ? "ThrowMessage(error, a1)" : "Throw(error, operation)";
        body.AppendLine($"        if (error != 0) ObjCException.{fail};");
        if (result != "void") body.AppendLine("        return result;");
        return $$"""
                [DllImport(ObjCException.Library, ExactSpelling = true)]
                private static extern nint pomme_v1_{{method}}({{string.Join(", ", signature)}});
                internal static {{result}} {{method}}({{managed}})
                {
            {{body}}    }
            """;
    }

    private string NativeTrampoline(string method, string[] parameters, string result, bool message)
    {
        var types = parameters.Select(NativeType).ToArray();
        if (message)
        {
            types[0] = "id";
            types[1] = "SEL";
        }
        var prototype = types.Select((t, i) => $"{t} a{i}").ToList();
        var args = string.Join(", ", types.Select((_, i) => $"a{i}"));
        var returnType = NativeType(result);
        var target = message ? "objc_msgSend" : "target";
        if (!message) prototype.Insert(0, "void *target");
        if (result != "void") prototype.Add($"{returnType} *result");

        var input = types.Length == 0 ? "void" : string.Join(", ", types);
        var call = $"(({returnType} (*)({input})){target})({args});";
        if (result != "void") call = "*result = " + call;
        if (message && _nativeRecords.Contains(result))
            call = $"if (!a0) {{ *result = ({returnType}){{0}}; return NULL; }}\n        " + call;

        return $$"""
            POMME_EXPORT PommeError *pomme_v1_{{method}}({{string.Join(", ", prototype)}})
            {
                POMME_PROTECT(
                    {{call}}
                );
            }
            """;
    }

    private void WriteDispatch(string output)
    {
        foreach (var (partition, methods) in _managedCalls)
        {
            var file = new StringBuilder("// <auto-generated by Pomme.CodeGen />\nusing System.Runtime.InteropServices;\nnamespace Pomme;\n");
            file.AppendLine($"internal static unsafe class {CallContainer(partition)}");
            file.AppendLine("{");
            foreach (var method in methods.Values) file.AppendLine(method);
            file.AppendLine("}");
            File.WriteAllText(Path.Combine(output, partition, "Dispatch.gen.cs"), file.ToString());
        }

        var native = new StringBuilder("// Generated by Pomme.CodeGen. Do not edit.\n#import \"PommeException.h\"\n");
        native.Append(_records);
        foreach (var call in _nativeCalls.Values) native.AppendLine(call);
        File.WriteAllText(Path.Combine(output, "Dispatch.gen.m"), native.ToString());
        Console.WriteLine($"Protected {_nativeCalls.Count} distinct call signatures with {_nativeRecords.Count} aggregate layouts.");
    }
}
