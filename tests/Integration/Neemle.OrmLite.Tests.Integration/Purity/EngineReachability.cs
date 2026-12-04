using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Neemle.OrmLite.Tests.Integration.Purity;

/// <summary>
/// The Integration purity check (ORML-161 AD4): for every test method of an assembly, the call graph inside that assembly
/// reaches at least one symbol of the engine list (tests/engine-apis.txt), the mirror of the Unit ban. It reads the IL of
/// the assembly with System.Reflection.Metadata and holds no list of its own.
/// The graph. A test method is a public method with a Fact or Theory attribute (any attribute whose type name ends with
/// FactAttribute or TheoryAttribute, or derives from one in this assembly). From a method the edges are: every method of
/// this assembly it calls, creates (newobj) or takes by ldftn or ldvirtftn, and for a virtual call or an interface call the
/// overrides and implementations in this assembly (class hierarchy analysis, by name and parameter count). Two more rules
/// carry the fixture and the compiler-generated shapes: (1) a method that touches a type of this assembly other than its own
/// (it calls a method of it, creates it, or reads or writes a field of it) reaches the non-test methods of that type, of its
/// base classes and of its subclasses here, because that is a fixture or a base class the test uses; (2) a method that
/// references a compiler-generated type nested in its own class (the state machine of an async method, the closure
/// class of a lambda: through a field, a local, a generic argument of the builder call) reaches all the methods of that
/// type. A test method of the class itself is never reached by the first rule (a test is judged by what it reaches), and a
/// class that takes a fixture in its constructor but whose method never touches it reaches nothing. What runs for every
/// test of the class is part of each test: the type initializer, the constructors and InitializeAsync, DisposeAsync and
/// Dispose of the class itself (code the class wrote, not a fixture it was handed).
/// A listed symbol is reached by a call, creation or ldftn of the method (an M: entry names one overload by its parameter
/// types) or by any member, creation or type token of the type (a T: entry), found in a method of the graph; the entry may
/// name a method of this assembly itself (the consumer-build harness).
/// </summary>
internal sealed class EngineReachability
{
    private readonly MetadataReader _md;
    private readonly PEReader _pe;
    private readonly HashSet<string> _methods;
    private readonly HashSet<string> _types;
    private readonly Dictionary<MethodDefinitionHandle, string> _name = new();
    private readonly Dictionary<TypeDefinitionHandle, List<MethodDefinitionHandle>> _methodsOf = new();
    private readonly Dictionary<TypeDefinitionHandle, List<TypeDefinitionHandle>> _directlyDerived = new();
    private readonly Dictionary<string, TypeDefinitionHandle> _typeByName = new();
    private readonly Dictionary<MethodDefinitionHandle, bool> _reaches = new();
    private static readonly Dictionary<ushort, OperandType> Operands = BuildOperands();

    private EngineReachability(PEReader pe, IEnumerable<string> banned)
    {
        _pe = pe;
        _md = pe.GetMetadataReader();
        var ids = banned.ToList();
        _methods = ids.Where(i => i.StartsWith("M:", StringComparison.Ordinal)).Select(i => i[2..]).ToHashSet(StringComparer.Ordinal);
        _types = ids.Where(i => i.StartsWith("T:", StringComparison.Ordinal)).Select(i => i[2..]).ToHashSet(StringComparer.Ordinal);
        foreach (var th in _md.TypeDefinitions)
        {
            var def = _md.GetTypeDefinition(th);
            _methodsOf[th] = def.GetMethods().ToList();
            _typeByName[TypeName(th)] = th;
            foreach (var mh in def.GetMethods()) _name[mh] = _md.GetString(_md.GetMethodDefinition(mh).Name);
        }
        foreach (var th in _md.TypeDefinitions)
            foreach (var parent in Parents(th))
                (_directlyDerived.TryGetValue(parent, out var list) ? list : _directlyDerived[parent] = []).Add(th);
    }

    /// <summary>The test methods of the assembly with whether each one reaches an engine API.</summary>
    internal static IReadOnlyList<(string Method, bool Reaches)> Analyze(byte[] assembly, IEnumerable<string> banned)
    {
        using var pe = new PEReader(ImmutableArray.Create(assembly));
        return new EngineReachability(pe, banned).Judge();
    }

    internal static IReadOnlyList<(string Method, bool Reaches)> Analyze(string path, IEnumerable<string> banned)
    {
        using var pe = new PEReader(File.OpenRead(path));
        return new EngineReachability(pe, banned).Judge();
    }

    private List<(string, bool)> Judge()
    {
        var result = new List<(string, bool)>();
        foreach (var th in _md.TypeDefinitions)
            foreach (var mh in _methodsOf[th].Where(IsTest))
                result.Add((TypeName(th) + "." + _name[mh], IsCheckItself(th) || Reaches(mh)));
        return result;
    }

    // The tests of this check read the assembly as data and reach no engine: they are the check, not subjects of it. The one
    // exemption is the class that runs the check on the assembly (the planted-code proofs of the folder are judged like any test).
    private bool IsCheckItself(TypeDefinitionHandle type) =>
        _md.GetString(_md.GetTypeDefinition(Outer(type)).Name) == "EngineReachabilityTests"
        && _md.GetString(_md.GetTypeDefinition(Outer(type)).Namespace).EndsWith(".Integration.Purity", StringComparison.Ordinal);

    // ---- the graph ----

    private bool Reaches(MethodDefinitionHandle start)
    {
        if (_reaches.TryGetValue(start, out var known)) return known;
        var seen = new HashSet<MethodDefinitionHandle> { start };
        var work = new Stack<MethodDefinitionHandle>();
        work.Push(start);
        // the code that runs for every test of the class: its type initializer, its constructors and its xUnit lifetime methods
        var type = _md.GetMethodDefinition(start).GetDeclaringType();
        foreach (var m in _methodsOf[type].Where(m => _name[m] is ".cctor" or ".ctor" or "InitializeAsync" or "DisposeAsync" or "Dispose"))
            if (seen.Add(m)) work.Push(m);
        var found = false;
        while (work.Count > 0 && !found)
        {
            var (edges, hit) = Edges(work.Pop());
            if (hit) found = true;
            else
                foreach (var next in edges)
                    if (seen.Add(next)) work.Push(next);
        }
        _reaches[start] = found;
        return found;
    }

    private readonly Dictionary<MethodDefinitionHandle, (List<MethodDefinitionHandle>, bool)> _edges = new();

    // the methods one method leads to, and whether the method itself uses a listed symbol
    private (List<MethodDefinitionHandle>, bool) Edges(MethodDefinitionHandle method)
    {
        if (_edges.TryGetValue(method, out var cached)) return cached;
        var hit = false;
        var edges = new List<MethodDefinitionHandle>();
        var def = _md.GetMethodDefinition(method);
        if (def.RelativeVirtualAddress != 0)
        {
            var own = def.GetDeclaringType();
            var body = _pe.GetMethodBody(def.RelativeVirtualAddress);
            var reader = body.GetILReader();
            while (reader.RemainingBytes > 0 && !hit)
            {
                var op = ReadOpCode(ref reader);
                var kind = Operands[(ushort)op];
                if (kind is OperandType.InlineMethod or OperandType.InlineTok or OperandType.InlineField or OperandType.InlineType)
                    Operand(MetadataTokens.EntityHandle(reader.ReadInt32()), own, op is ILOpCode.Callvirt or ILOpCode.Ldvirtftn, edges, ref hit);
                else SkipOperand(ref reader, kind);
            }
            if (!hit)
                foreach (var local in LocalAndSpecTypes(body)) ExpandNested(local, own, edges);
        }
        return _edges[method] = (edges, hit);
    }

    private void Operand(EntityHandle handle, TypeDefinitionHandle own, bool virtualCall, List<MethodDefinitionHandle> edges, ref bool hit)
    {
        switch (handle.Kind)
        {
            case HandleKind.MethodDefinition:
                var mh = (MethodDefinitionHandle)handle;
                if (_methods.Contains(Id(mh)) || _types.Contains(TypeName(_md.GetMethodDefinition(mh).GetDeclaringType()))) { hit = true; return; }
                Reach(mh, own, virtualCall, edges);
                break;
            case HandleKind.MethodSpecification:
                var spec = _md.GetMethodSpecification((MethodSpecificationHandle)handle);
                foreach (var arg in spec.DecodeSignature(new NamesProvider(this), default)) NestedByName(arg, own, edges);
                Operand(spec.Method, own, virtualCall, edges, ref hit);
                break;
            case HandleKind.MemberReference:
                MemberReferenceOperand((MemberReferenceHandle)handle, own, virtualCall, edges, ref hit);
                break;
            case HandleKind.FieldDefinition:
                var fh = (FieldDefinitionHandle)handle;
                var fieldType = _md.GetFieldDefinition(fh).GetDeclaringType();
                if (_types.Contains(TypeName(fieldType))) { hit = true; return; }
                Touch(fieldType, own, edges);
                break;
            case HandleKind.TypeReference:
            case HandleKind.TypeSpecification:
                if (_types.Contains(StripGeneric(TypeNameOf(handle)))) hit = true;
                else NestedByName(TypeNameOf(handle), own, edges);
                break;
            case HandleKind.TypeDefinition:
                var td = (TypeDefinitionHandle)handle;
                if (_types.Contains(TypeName(td))) { hit = true; return; }
                ExpandNested(td, own, edges);
                break;
        }
    }

    private void MemberReferenceOperand(MemberReferenceHandle handle, TypeDefinitionHandle own, bool virtualCall, List<MethodDefinitionHandle> edges, ref bool hit)
    {
        var member = _md.GetMemberReference(handle);
        var parent = member.Parent;
        var parentName = StripGeneric(TypeNameOf(parent));
        if (_types.Contains(parentName)) { hit = true; return; }
        if (member.GetKind() == MemberReferenceKind.Method)
        {
            var key = parentName + "." + MethodKey(_md.GetString(member.Name), member.DecodeMethodSignature(new NamesProvider(this), default));
            if (_methods.Contains(key)) { hit = true; return; }
        }
        // a member of a generic type of this assembly, reached through its instantiation (a base class with a type argument)
        if (_typeByName.TryGetValue(parentName, out var local))
        {
            var name = _md.GetString(member.Name);
            foreach (var mh in _methodsOf[local].Where(m => _name[m] == name))
                if (member.GetKind() != MemberReferenceKind.Method || ParamCount(mh) == member.DecodeMethodSignature(new NamesProvider(this), default).ParameterTypes.Length)
                    Reach(mh, own, virtualCall, edges);
            if (member.GetKind() == MemberReferenceKind.Field) Touch(local, own, edges);
        }
    }

    // a call, creation or function pointer to a method of this assembly
    private void Reach(MethodDefinitionHandle target, TypeDefinitionHandle own, bool virtualCall, List<MethodDefinitionHandle> edges)
    {
        edges.Add(target);
        var type = _md.GetMethodDefinition(target).GetDeclaringType();
        Touch(type, own, edges);
        var def = _md.GetMethodDefinition(target);
        if (!virtualCall && !def.Attributes.HasFlag(MethodAttributes.Virtual)) return;
        var name = _name[target];
        foreach (var derived in Descendants(type))
            foreach (var mh in _methodsOf[derived].Where(m => Overrides(m, name, ParamCount(target)))) edges.Add(mh);
    }

    private bool Overrides(MethodDefinitionHandle candidate, string name, int count) =>
        (_name[candidate] == name || _name[candidate].EndsWith("." + name, StringComparison.Ordinal)) && ParamCount(candidate) == count;

    private int ParamCount(MethodDefinitionHandle method) =>
        _md.GetMethodDefinition(method).DecodeSignature(new NamesProvider(this), default).ParameterTypes.Length;

    // rule 1: touching another type of this assembly reaches its constructors and lifetime methods, its bases' and its subclasses'
    private void Touch(TypeDefinitionHandle touched, TypeDefinitionHandle own, List<MethodDefinitionHandle> edges)
    {
        if (Outer(touched) == Outer(own))
        {
            // rule 2: a compiler-generated type nested in the caller's own class is part of the caller (the class itself
            // is not: a test is judged by what it reaches, not by what the other methods of its class reach)
            // (`<>c`, the holder of the non-capturing lambdas of a class, is shared by all its methods: it is reached through
            // the ldftn of the one lambda a method takes, never as a whole)
            if (touched != own && touched != Outer(touched) && _md.GetString(_md.GetTypeDefinition(touched).Name) != "<>c")
                edges.AddRange(_methodsOf[touched]);
            return;
        }
        var family = new HashSet<TypeDefinitionHandle> { touched };
        foreach (var b in Ancestors(touched)) family.Add(b);
        foreach (var d in Descendants(touched)) family.Add(d);
        // only what runs by itself when the type is used (its initializers, constructors and xUnit lifetime methods, the
        // base's and the subclasses' too); the other methods are reached when called, not by the type being near
        foreach (var t in family) edges.AddRange(_methodsOf[t].Where(m => _name[m] is ".cctor" or ".ctor" or "InitializeAsync" or "DisposeAsync" or "Dispose"));
    }

    private void ExpandNested(TypeDefinitionHandle type, TypeDefinitionHandle own, List<MethodDefinitionHandle> edges)
    {
        if (Outer(type) == Outer(own) && type != own) edges.AddRange(_methodsOf[type]);
    }

    private void NestedByName(string typeName, TypeDefinitionHandle own, List<MethodDefinitionHandle> edges)
    {
        foreach (var part in typeName.Split(['{', '}', ',', '[', ']', '@', '*'], StringSplitOptions.RemoveEmptyEntries))
            if (_typeByName.TryGetValue(part, out var type)) ExpandNested(type, own, edges);
    }

    // the types of the local variables of a body, where a state machine struct sits
    private IEnumerable<TypeDefinitionHandle> LocalAndSpecTypes(MethodBodyBlock body)
    {
        if (body.LocalSignature.IsNil) yield break;
        var sig = _md.GetStandaloneSignature(body.LocalSignature);
        foreach (var local in sig.DecodeLocalSignature(new NamesProvider(this), default))
            foreach (var part in local.Split(['{', '}', ',', '[', ']', '@', '*'], StringSplitOptions.RemoveEmptyEntries))
                if (_typeByName.TryGetValue(part, out var type)) yield return type;
    }

    // ---- types ----

    private TypeDefinitionHandle Outer(TypeDefinitionHandle type)
    {
        for (var d = _md.GetTypeDefinition(type); !d.GetDeclaringType().IsNil; d = _md.GetTypeDefinition(type = d.GetDeclaringType())) { }
        return type;
    }

    private IEnumerable<TypeDefinitionHandle> Parents(TypeDefinitionHandle type)
    {
        var def = _md.GetTypeDefinition(type);
        if (!def.BaseType.IsNil && BaseHandle(def.BaseType) is { IsNil: false } b) yield return b;
        foreach (var i in def.GetInterfaceImplementations())
            if (BaseHandle(_md.GetInterfaceImplementation(i).Interface) is { IsNil: false } h) yield return h;
    }

    // a base type that is a type of this assembly, also as an instantiation of a generic one
    private TypeDefinitionHandle BaseHandle(EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => (TypeDefinitionHandle)handle,
        HandleKind.TypeSpecification or HandleKind.TypeReference
            when _typeByName.TryGetValue(StripGeneric(TypeNameOf(handle)), out var t) => t,
        _ => default,
    };

    private IEnumerable<TypeDefinitionHandle> Ancestors(TypeDefinitionHandle type)
    {
        var seen = new HashSet<TypeDefinitionHandle>();
        var work = new Stack<TypeDefinitionHandle>(Parents(type));
        while (work.Count > 0)
            if (seen.Add(work.Peek())) { var t = work.Pop(); yield return t; foreach (var p in Parents(t)) work.Push(p); }
            else work.Pop();
    }

    private IEnumerable<TypeDefinitionHandle> Descendants(TypeDefinitionHandle type)
    {
        var seen = new HashSet<TypeDefinitionHandle>();
        var work = new Stack<TypeDefinitionHandle>();
        work.Push(type);
        while (work.Count > 0)
            foreach (var d in _directlyDerived.GetValueOrDefault(work.Pop()) ?? [])
                if (seen.Add(d)) { yield return d; work.Push(d); }
    }

    private string TypeName(TypeDefinitionHandle handle)
    {
        var def = _md.GetTypeDefinition(handle);
        var name = _md.GetString(def.Name);
        if (!def.GetDeclaringType().IsNil) return TypeName(def.GetDeclaringType()) + "." + name;
        var ns = _md.GetString(def.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    private string TypeName(TypeReferenceHandle handle)
    {
        var reference = _md.GetTypeReference(handle);
        var name = _md.GetString(reference.Name);
        if (reference.ResolutionScope.Kind == HandleKind.TypeReference) return TypeName((TypeReferenceHandle)reference.ResolutionScope) + "." + name;
        var ns = _md.GetString(reference.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    private string TypeNameOf(EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => TypeName((TypeDefinitionHandle)handle),
        HandleKind.TypeReference => TypeName((TypeReferenceHandle)handle),
        HandleKind.TypeSpecification => _md.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(new NamesProvider(this), default),
        _ => "",
    };

    private static string StripGeneric(string name) => name.Split('{')[0].Split('[')[0];

    // the documentation id of a method of this assembly, without the "M:" of the list
    private string Id(MethodDefinitionHandle handle)
    {
        var def = _md.GetMethodDefinition(handle);
        return TypeName(def.GetDeclaringType()) + "." + MethodKey(_md.GetString(def.Name), def.DecodeSignature(new NamesProvider(this), default));
    }

    private static string MethodKey(string name, MethodSignature<string> signature)
    {
        var id = name == ".ctor" ? "#ctor" : name == ".cctor" ? "#cctor" : name;
        if (signature.GenericParameterCount > 0) id += "``" + signature.GenericParameterCount;
        return signature.ParameterTypes.Length == 0 ? id : id + "(" + string.Join(",", signature.ParameterTypes) + ")";
    }

    // ---- tests ----

    private bool IsTest(MethodDefinitionHandle handle)
    {
        var def = _md.GetMethodDefinition(handle);
        if (!def.Attributes.HasFlag(MethodAttributes.Public)) return false;
        foreach (var a in def.GetCustomAttributes())
        {
            var ctor = _md.GetCustomAttribute(a).Constructor;
            var type = ctor.Kind switch
            {
                HandleKind.MemberReference => _md.GetMemberReference((MemberReferenceHandle)ctor).Parent,
                HandleKind.MethodDefinition => (EntityHandle)_md.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType(),
                _ => default,
            };
            if (IsFactLike(type)) return true;
        }
        return false;
    }

    private bool IsFactLike(EntityHandle type)
    {
        if (type.IsNil) return false;
        var name = TypeNameOf(type);
        if (name.EndsWith("FactAttribute", StringComparison.Ordinal) || name.EndsWith("TheoryAttribute", StringComparison.Ordinal)) return true;
        return type.Kind == HandleKind.TypeDefinition && Ancestors((TypeDefinitionHandle)type).Any(t => IsFactLike(t));
    }

    // ---- IL ----

    private static ILOpCode ReadOpCode(ref BlobReader reader)
    {
        var b = reader.ReadByte();
        return (ILOpCode)(b == 0xFE ? 0xFE00 | reader.ReadByte() : b);
    }

    private static void SkipOperand(ref BlobReader reader, OperandType kind)
    {
        switch (kind)
        {
            case OperandType.InlineNone: break;
            case OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar: reader.Offset += 1; break;
            case OperandType.InlineVar: reader.Offset += 2; break;
            case OperandType.InlineI8 or OperandType.InlineR: reader.Offset += 8; break;
            case OperandType.InlineSwitch:
                var count = reader.ReadInt32();
                reader.Offset += 4 * count;
                break;
            default: reader.Offset += 4; break;
        }
    }

    private static Dictionary<ushort, OperandType> BuildOperands() => typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => (ushort)o.Value, o => o.OperandType);

    // ---- signatures as documentation-id text ----

    private sealed class NamesProvider(EngineReachability owner) : ISignatureTypeProvider<string, object?>
    {
        public string GetPrimitiveType(PrimitiveTypeCode code) => code switch
        {
            PrimitiveTypeCode.Void => "System.Void", PrimitiveTypeCode.Boolean => "System.Boolean", PrimitiveTypeCode.Char => "System.Char",
            PrimitiveTypeCode.SByte => "System.SByte", PrimitiveTypeCode.Byte => "System.Byte", PrimitiveTypeCode.Int16 => "System.Int16",
            PrimitiveTypeCode.UInt16 => "System.UInt16", PrimitiveTypeCode.Int32 => "System.Int32", PrimitiveTypeCode.UInt32 => "System.UInt32",
            PrimitiveTypeCode.Int64 => "System.Int64", PrimitiveTypeCode.UInt64 => "System.UInt64", PrimitiveTypeCode.Single => "System.Single",
            PrimitiveTypeCode.Double => "System.Double", PrimitiveTypeCode.String => "System.String", PrimitiveTypeCode.Object => "System.Object",
            PrimitiveTypeCode.IntPtr => "System.IntPtr", PrimitiveTypeCode.UIntPtr => "System.UIntPtr", PrimitiveTypeCode.TypedReference => "System.TypedReference",
            _ => code.ToString(),
        };

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => owner.TypeName(handle);

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => owner.TypeName(handle);

        public string GetTypeFromSpecification(MetadataReader reader, object? context, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, context);

        public string GetSZArrayType(string elementType) => elementType + "[]";

        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + string.Join(",", Enumerable.Repeat("0:", shape.Rank)) + "]";

        public string GetByReferenceType(string elementType) => elementType + "@";

        public string GetPointerType(string elementType) => elementType + "*";

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "{" + string.Join(",", typeArguments) + "}";

        public string GetGenericMethodParameter(object? context, int index) => "``" + index;

        public string GetGenericTypeParameter(object? context, int index) => "`" + index;

        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;

        public string GetPinnedType(string elementType) => elementType;
    }
}
