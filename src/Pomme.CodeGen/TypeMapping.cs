// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

using CppAst;
using CppAst.CodeGen.CSharp;

namespace Pomme.CodeGen;

internal sealed partial class GeneratorApp
{
    // One arm64 LP64 mapping. Never approximate an unknown by-value ABI with a pointer.
    private string? Map(CppType type) => type switch
    {
        CppQualifiedType q => Map(q.ElementType),
        CppTypedef { Name: "NSInteger" } => "nint",
        CppTypedef { Name: "NSUInteger" or "size_t" } => "nuint",
        CppTypedef t => _types.TryGetValue(t, out var reference) ? reference : Map(t.ElementType),
        CppPrimitiveType { Kind: CppPrimitiveKind.Void } => "void",
        CppPrimitiveType { Kind: CppPrimitiveKind.Bool } => "bool",
        CppPrimitiveType { Kind: CppPrimitiveKind.Float } => "float",
        CppPrimitiveType { Kind: CppPrimitiveKind.Double } => "double",
        CppPrimitiveType { Kind: CppPrimitiveKind.ObjCObject } or CppTemplateParameterType => "ObjCRuntime.ObjCObject",
        CppPrimitiveType { Kind: CppPrimitiveKind.ObjCClass } => "ObjCRuntime.ObjCClass",
        CppPrimitiveType { Kind: CppPrimitiveKind.ObjCSel } => "ObjCRuntime.ObjCSelector",
        CppClass { Name: "Protocol" } => "ObjCRuntime.ObjCProtocol",
        CppObjCGenericType { ObjCProtocolRefs.Count: 1, BaseType: CppPrimitiveType { Kind: CppPrimitiveKind.ObjCObject } } g =>
            Map(g.ObjCProtocolRefs[0]) ?? "ObjCRuntime.ObjCObject",
        CppObjCGenericType g => Map(g.BaseType),
        CppPointerType { ElementType: CppClass { Name: "Protocol" } } => "ObjCRuntime.ObjCProtocol",
        // Clang 23 keeps aliases such as MPSImageBatch between '*' and NSArray<T>.
        // Collapse exactly the object indirection, never a second pointer (e.g. NSError **).
        CppPointerType p when Unwrap(p.ElementType) is CppClass { IsObjCType: true } or CppObjCGenericType =>
            Map(p.ElementType) ?? "ObjCRuntime.ObjCObject",
        CppPointerType p => Reference(p) ?? Pointer(p.ElementType),
        CppArrayType a => Pointer(a.ElementType),
        { TypeKind: CppTypeKind.ObjCBlockFunction } => "nint",
        _ => _types.GetValueOrDefault(type) ?? Integer(type)
    };

    private string Pointer(CppType element)
    {
        // A pointer to an array addresses contiguous elements, not a table of row pointers.
        while (Unwrap(element) is CppArrayType array) element = array.ElementType;
        return Map(element) is { } mapped ? mapped + "*" : "void*";
    }

    // The declared parameters, or null when they are unknown. For a block or function pointer
    // spelled inside the return type, CppAst lists the parameters of that type first and does not
    // separate them. A selector tells how many belong to the method. A C function does not.
    private static CppParameter[]? Parameters(CppFunction f)
    {
        if (f.Parent is CppClass { IsObjCType: true })
        {
            var count = f.Name.Count(c => c == ':');
            return f.Parameters.Count >= count
                ? f.Parameters.Skip(f.Parameters.Count - count).ToArray()
                : throw new InvalidOperationException($"{f.Name} has only {f.Parameters.Count} parameters.");
        }
        var result = f.ReturnType;
        while (result is CppQualifiedType or CppPointerType)
            result = result is CppQualifiedType q ? q.ElementType : ((CppPointerType)result).ElementType;
        return result is CppFunctionTypeBase && f.Parameters.Count > 0 ? null : f.Parameters.ToArray();
    }

    private static string? Integer(CppType type) => type.GetCanonicalType() is CppPrimitiveType p ? p.Kind switch
    {
        CppPrimitiveKind.Char => "sbyte",
        CppPrimitiveKind.UnsignedChar => "byte",
        CppPrimitiveKind.Short => "short",
        CppPrimitiveKind.UnsignedShort => "ushort",
        CppPrimitiveKind.Int or CppPrimitiveKind.WChar => "int",
        CppPrimitiveKind.UnsignedInt => "uint",
        CppPrimitiveKind.Long or CppPrimitiveKind.LongLong => "long",
        CppPrimitiveKind.UnsignedLong or CppPrimitiveKind.UnsignedLongLong => "ulong",
        _ => null
    } : null;

    // Inline header functions have no exported address. Metal.Inlines.cs implements these.
    private static readonly HashSet<string> MetalHelpers =
    [
        "MTLOriginMake", "MTLSizeMake", "MTLRegionMake1D", "MTLRegionMake2D", "MTLRegionMake3D",
        "MTLSamplePositionMake", "MTLCoordinate2DMake", "MTLClearColorMake", "MTLTextureSwizzleChannelsMake",
        "MTLIndirectCommandBufferExecutionRangeMake", "MTL4BufferRangeMake", "MTLPackedFloat3Make",
        "MTLPackedFloatQuaternionMake"
    ];

    // Only named SDK handles whose pointee is incomplete. Never manufacture a
    // by-value layout, reinterpret an Objective-C object, or erase an extra '*'.
    private bool IsOpaqueReference(CppTypedef type) =>
        type.Name.EndsWith("Ref", StringComparison.Ordinal) && PublicSymbol(type.Name) && !Unavailable(type) &&
        type.ElementType is CppPointerType pointer &&
        Unwrap(pointer.ElementType) is CppClass { ClassKind: CppClassKind.Struct, IsDefinition: false };

    private readonly Dictionary<(CppClass Record, CppTypeQualifier? Qualifier), string?> _references = new();
    private readonly HashSet<string> _cfReferences = new(StringComparer.Ordinal);

    private void IndexReferences(CppElement[] declarations)
    {
        // A Ref suffix alone does not grant CF ownership (e.g. CGPDFDictionaryRef).
        // CVBuffer is the common base of the CVPixelBuffer and CVMetalTexture aliases.
        _cfReferences.Add("CVBufferRef");
        foreach (var function in declarations.OfType<CppFunction>())
        {
            const string suffix = "GetTypeID";
            if (function.Parameters.Count == 0 && function.ReturnType is CppTypedef { Name: "CFTypeID" } &&
                function.Name.EndsWith(suffix, StringComparison.Ordinal) && !Unavailable(function))
                _cfReferences.Add(function.Name[..^suffix.Length] + "Ref");
        }

        foreach (var (type, name) in _types)
        {
            if (type is not CppTypedef reference || ReferenceKey(reference) is not { } key) continue;
            // Do not guess if two opaque handles have the same qualified pointee.
            if (!_references.TryAdd(key, name)) _references[key] = null;
        }
    }

    private static (CppClass Record, CppTypeQualifier? Qualifier)? ReferenceKey(CppType type)
    {
        // Clang can expose an attributed declaration as its canonical pointer rather
        // than the typedef. Ignore top-level const, but not const on the pointee:
        // CFStringRef and CFMutableStringRef share the same record.
        var canonical = type.GetCanonicalType();
        if (canonical is CppQualifiedType outer) canonical = outer.ElementType;
        if (canonical is not CppPointerType pointer) return null;
        return pointer.ElementType switch
        {
            CppClass record => (record, null),
            CppQualifiedType { ElementType: CppClass record } q => (record, q.Qualifier),
            _ => null
        };
    }

    // Recover the named handle behind a canonical pointer, unless its package is out of reach.
    private string? Reference(CppPointerType type) =>
        ReferenceKey(type) is { } key && _references.GetValueOrDefault(key) is { } name &&
        Reaches(_partition, Partition(name.Split('.')[0])) ? name : null;

    private void WriteOpaqueReference(CppTypedef reference, string name)
    {
        var cfType = _cfReferences.Contains(reference.Name.Replace("Mutable", "", StringComparison.Ordinal));
        var contract = cfType ? " : CoreFoundation.ICFTypeRef" : "";
        _writer.WriteLine("/// <summary>Opaque native pointer. Copies do not retain. Follow the creating API's ownership rule.</summary>");
        _writer.WriteLine($"public readonly partial record struct {name}(nint Handle){contract}");
        _writer.OpenBraceBlock();
        _writer.WriteLine("public bool IsNull => Handle == 0;");
        _writer.WriteLine($"public static implicit operator void*({name} value) => (void*)value.Handle;");
        _writer.WriteLine($"public static explicit operator {name}(void* pointer) => new((nint)pointer);");
        _writer.CloseBraceBlock();
    }

    // Older C headers name a record or an enum twice: typedef struct _NSRange { ... } NSRange.
    // Bind the documented name, not the tag. Never choose between two candidates. A tag without
    // an underscore can be a documented name that has aliases, such as MTLSamplePosition and
    // MTLCoordinate2D. It gives way only to the same name in another case or with another suffix.
    private Dictionary<CppType, string> PublicNames()
    {
        var names = new Dictionary<CppType, string>();
        foreach (var alias in _sdk.Typedefs)
        {
            if (alias.ElementType is not (CppClass { ClassKind: CppClassKind.Struct } or CppEnum) ||
                alias.ElementType is not ICppMember { Name: { Length: > 0 } tag } || tag == alias.Name ||
                !PublicSymbol(alias.Name) || tag[0] != '_' && Stem(tag) != Stem(alias.Name) ||
                Framework(alias) is not { } framework || framework != Framework(alias.ElementType)) continue;
            if (!names.TryAdd(alias.ElementType, alias.Name) && names[alias.ElementType] != alias.Name)
                throw new InvalidOperationException($"{alias.ElementType} has two public names: {names[alias.ElementType]} and {alias.Name}");
        }
        return names;

        static string Stem(string name)
        {
            foreach (var suffix in (string[])["_struct", "_s", "_t"])
                if (name.EndsWith(suffix, StringComparison.Ordinal)) name = name[..^suffix.Length];
            return name.ToLowerInvariant();
        }
    }

    // A C typedef shares its spelling with an unrelated record or a pointer to it, as in
    // typedef struct X { ... } *X. The bound record would silently take the documented name.
    private void CheckPublicNames()
    {
        var types = _types.Where(pair => pair.Key is CppClass { ClassKind: CppClassKind.Struct } or CppEnum)
            .ToDictionary(pair => pair.Value, pair => pair.Key);
        foreach (var alias in _sdk.Typedefs)
        {
            if (Framework(alias) is { } framework && types.TryGetValue($"{framework}.{alias.Name}", out var type) && Unwrap(alias) != type)
                throw new InvalidOperationException($"{framework}.{alias.Name} names both {type} and {alias.ElementType}");
        }
    }

    private static bool PackedFloat3(CppClass c) =>
        c.Name == "_MTLPackedFloat3" && c.SizeOf == 12 && c.AlignOf == 4 && Framework(c) == "Metal";

    private static bool SupportedStruct(CppClass c) =>
        PackedFloat3(c) ||
        c.IsDefinition && c.AlignOf is > 0 and <= 8 && c.SizeOf > 0 && c.Fields.Count > 0 &&
        c.Fields.All(f => !f.IsBitField && Identifier(f.Name) && SupportedField(f.Type));

    private static bool SupportedField(CppType t) => t switch
    {
        CppQualifiedType q => SupportedField(q.ElementType),
        CppTypedef d => SupportedField(d.ElementType),
        CppPointerType or CppEnum => true,
        CppArrayType { Size: > 0 } a => ArrayElement(a.ElementType) && SupportedField(a.ElementType),
        CppClass { ClassKind: CppClassKind.Struct } c => Framework(c) != null && Identifier(c.Name) && SupportedStruct(c),
        CppPrimitiveType { Kind: CppPrimitiveKind.Bool or CppPrimitiveKind.Float or CppPrimitiveKind.Double
            or CppPrimitiveKind.ObjCClass or CppPrimitiveKind.ObjCObject or CppPrimitiveKind.ObjCSel } => true,
        _ => Integer(t) != null
    };

    private static CppType Unwrap(CppType type)
    {
        while (type is CppTypedef or CppQualifiedType)
            type = type is CppTypedef t ? t.ElementType : ((CppQualifiedType)type).ElementType;
        return type;
    }

    private static bool ArrayElement(CppType element) =>
        Unwrap(element) is CppPrimitiveType or CppEnum or CppClass { ClassKind: CppClassKind.Struct };

    private void WriteStruct(CppClass s, string name)
    {
        // Anonymous overlapping x/y/z and elements[3] views, not a 16-byte SIMD vector.
        if (PackedFloat3(s)) return;
        _writer.WriteLine($"[StructLayout(LayoutKind.Explicit, Size = {s.SizeOf}, Pack = {s.AlignOf})]");
        var valueKind = name is "CGPoint" or "CGSize" or "CGRect" or "CGVector" or "CGAffineTransform" or "NSRange" or "CFRange" or "MTLSize" or "MTLRegion" or "MTLOrigin"
            ? "record struct" : "struct";
        _writer.WriteLine($"public partial {valueKind} {name}");
        _writer.OpenBraceBlock();
        foreach (var field in s.Fields)
        {
            Record(field, $"{_types[s]}.{field.Name}");
            string type;
            if (Unwrap(field.Type) is CppArrayType array)
            {
                var element = Map(array.ElementType) ?? throw new InvalidOperationException($"Unknown {name}.{field.Name} element");
                type = $"Array_{field.Name}";
                _writer.WriteLine($"[System.Runtime.CompilerServices.InlineArray({array.Size})]");
                _writer.WriteLine($"public struct {type} {{ private {element} _element0; }}");
            }
            else
                type = Map(field.Type) ?? throw new InvalidOperationException($"Unknown {name}.{field.Name}");
            _writer.WriteLine($"[FieldOffset({field.Offset})] public {type} {CSharpHelper.EscapeName(field.Name)};");
        }
        _writer.CloseBraceBlock();
    }

    private void WriteEnum(CppEnum e, string name)
    {
        var type = Integer(e.IntegerType);
        _writer.WriteLine($"public enum {name} : {type}");
        _writer.OpenBraceBlock();
        foreach (var item in e.Items)
        {
            Record(item, $"{_types[e]}.{item.Name}");
            _writer.WriteLine($"{CSharpHelper.EscapeName(item.Name)} = unchecked(({type}){item.Value}),");
        }
        _writer.CloseBraceBlock();
    }
}
