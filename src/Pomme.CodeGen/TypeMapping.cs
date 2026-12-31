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
        CppTypedef t => Map(t.ElementType),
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
        CppPointerType p when p.ElementType.GetCanonicalType() is CppClass { IsObjCType: true } or CppObjCGenericType =>
            Map(p.ElementType) ?? "ObjCRuntime.ObjCObject",
        CppPointerType p => Pointer(p.ElementType),
        CppArrayType a => Pointer(a.ElementType),
        { TypeKind: CppTypeKind.ObjCBlockFunction } => "nint",
        _ => _types.GetValueOrDefault(type) ?? Integer(type)
    };

    private string Pointer(CppType element) => Map(element) is { } mapped ? mapped + "*" : "void*";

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

    private static bool SupportedStruct(CppClass c) =>
        c.IsDefinition && c.AlignOf is > 0 and <= 8 && c.SizeOf > 0 && c.Fields.Count > 0 &&
        c.Fields.All(f => !f.IsBitField && Identifier(f.Name) && SupportedField(f.Type));

    private static bool SupportedField(CppType t) => t switch
    {
        CppQualifiedType q => SupportedField(q.ElementType),
        CppTypedef d => SupportedField(d.ElementType),
        CppPointerType or CppEnum => true,
        CppClass { ClassKind: CppClassKind.Struct } c => Framework(c) != null && Identifier(c.Name) && SupportedStruct(c),
        CppPrimitiveType { Kind: CppPrimitiveKind.Bool or CppPrimitiveKind.Float or CppPrimitiveKind.Double } => true,
        _ => Integer(t) != null
    };

    private void WriteStruct(CppClass s, string name)
    {
        _writer.WriteLine($"[StructLayout(LayoutKind.Explicit, Size = {s.SizeOf}, Pack = {s.AlignOf})]");
        _writer.WriteLine($"public partial struct {name}");
        _writer.OpenBraceBlock();
        foreach (var field in s.Fields)
        {
            var type = Map(field.Type) ?? throw new InvalidOperationException($"Unknown {name}.{field.Name}");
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
