using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Saffron.Testing;

namespace Saffron.Architecture.Tests;

/// <summary>A method that a test's compiled code calls or constructs, by its type's full name and its own name.</summary>
public readonly record struct CalledMethod(string Type, string Name);

/// <summary>
/// The test code under <c>tests/</c> as compiled, read as metadata and IL only: nothing is loaded or run. A test's code is its
/// method's IL and the IL of what the compiler made from it inside its class (lambdas, local functions, async state machines),
/// followed through calls to the class's own methods, so a rig built in a helper or a lambda is seen too.
/// </summary>
public sealed class CompiledTestCode : IDisposable
{
    private static readonly IReadOnlyDictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => (OpCode)field.GetValue(null)!)
        .ToDictionary(code => code.Value);

    private readonly List<PEReader> _readers;

    private CompiledTestCode(IReadOnlyList<CompiledAssembly> assemblies, List<PEReader> readers)
    {
        Assemblies = assemblies;
        _readers = readers;
    }

    public IReadOnlyList<CompiledAssembly> Assemblies { get; }

    /// <summary>
    /// Every project under <c>tests/</c>, as built in this test's own configuration. A project not built fails the read: a
    /// guard that cannot see a test project must not pass for it.
    /// </summary>
    public static CompiledTestCode ReadAll()
    {
        string configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        List<PEReader> readers = [];
        List<CompiledAssembly> assemblies = [];
        foreach (string project in Directory.EnumerateFiles(RepositoryRoot.Combine("tests"), "*.csproj", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(project);
            string assemblyName = System.Xml.Linq.XDocument.Load(project).Descendants("AssemblyName").FirstOrDefault()?.Value ?? name;
            string dll = Path.Combine(Path.GetDirectoryName(project)!, "bin", configuration, "net11.0", assemblyName + ".dll");
            if (!File.Exists(dll))
            {
                throw new InvalidOperationException($"{dll} is not built: build Saffron.slnx first, so every test project can be read.");
            }

            PEReader reader = new(File.OpenRead(dll));
            readers.Add(reader);
            assemblies.Add(new CompiledAssembly(name, name.EndsWith(".Tests", StringComparison.Ordinal), reader));
        }

        return new CompiledTestCode(assemblies, readers);
    }

    public void Dispose()
    {
        foreach (PEReader reader in _readers)
        {
            reader.Dispose();
        }
    }

    /// <summary>The methods a method's IL calls, constructs or takes a pointer to, as tokens.</summary>
    internal static IEnumerable<EntityHandle> MethodTokens(PEReader pe, MethodDefinition method)
    {
        if (method.RelativeVirtualAddress == 0)
        {
            yield break;
        }

        BlobReader il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILReader();
        while (il.RemainingBytes > 0)
        {
            byte first = il.ReadByte();
            short value = first == 0xFE ? (short)(0xFE00 | il.ReadByte()) : first;
            OpCode code = OpCodesByValue[value];
            if (code.OperandType == OperandType.InlineMethod)
            {
                yield return MetadataTokens.EntityHandle(il.ReadInt32());
                continue;
            }

            Skip(ref il, code.OperandType);
        }
    }

    private static void Skip(ref BlobReader il, OperandType operand)
    {
        int size = operand switch
        {
            OperandType.InlineNone => 0,
            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => 4 * il.ReadInt32(),
            _ => 4,
        };
        il.Offset += size;
    }
}

/// <summary>One compiled assembly under <c>tests/</c>.</summary>
public sealed class CompiledAssembly(string name, bool isTestProject, PEReader pe)
{
    private const string HostOnly = nameof(HostOnlyAttribute);

    private static readonly string[] TestAttributes = ["FactAttribute", "TheoryAttribute"];

    private readonly MetadataReader _metadata = pe.GetMetadataReader();

    public string Name { get; } = name;

    public bool IsTestProject { get; } = isTestProject;

    /// <summary>Every type, by full name (nested types as Outer/Inner).</summary>
    public IEnumerable<(string Name, TypeDefinitionHandle Handle)> Types =>
        _metadata.TypeDefinitions.Select(handle => (TypeName(handle), handle));

    /// <summary>A type's instance constructors.</summary>
    public IEnumerable<MethodDefinitionHandle> Constructors(TypeDefinitionHandle type) =>
        _metadata.GetTypeDefinition(type).GetMethods().Where(handle => _metadata.GetString(_metadata.GetMethodDefinition(handle).Name) == ".ctor");

    /// <summary>A type's test methods ([Fact] or [Theory], or an attribute derived by name from either).</summary>
    public IEnumerable<MethodDefinitionHandle> Tests(TypeDefinitionHandle type) =>
        _metadata.GetTypeDefinition(type).GetMethods().Where(handle =>
            AttributeNames(_metadata.GetMethodDefinition(handle).GetCustomAttributes()).Any(attribute => TestAttributes.Any(attribute.EndsWith)));

    public string MethodName(MethodDefinitionHandle method) => _metadata.GetString(_metadata.GetMethodDefinition(method).Name);

    /// <summary>Whether the method, its type or a type it is nested in is marked [HostOnly].</summary>
    public bool IsMarkedHostOnly(MethodDefinitionHandle method)
    {
        if (AttributeNames(_metadata.GetMethodDefinition(method).GetCustomAttributes()).Contains(HostOnly))
        {
            return true;
        }

        for (TypeDefinitionHandle type = _metadata.GetMethodDefinition(method).GetDeclaringType(); !type.IsNil; type = _metadata.GetTypeDefinition(type).GetDeclaringType())
        {
            if (AttributeNames(_metadata.GetTypeDefinition(type).GetCustomAttributes()).Contains(HostOnly))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// What <paramref name="start"/>'s code calls or constructs: its own IL, the IL of the methods of <paramref name="owner"/>
    /// and its nested types that it reaches (helpers, lambdas, local functions), and of each such method's async state machine.
    /// </summary>
    public IEnumerable<CalledMethod> Calls(MethodDefinitionHandle start, TypeDefinitionHandle owner)
    {
        HashSet<MethodDefinitionHandle> seen = [];
        Stack<MethodDefinitionHandle> pending = new([start]);
        while (pending.TryPop(out MethodDefinitionHandle handle))
        {
            if (!seen.Add(handle))
            {
                continue;
            }

            MethodDefinition method = _metadata.GetMethodDefinition(handle);
            foreach (MethodDefinitionHandle machineMethod in StateMachineMethods(method))
            {
                pending.Push(machineMethod);
            }

            foreach (EntityHandle token in CompiledTestCode.MethodTokens(pe, method))
            {
                if (token.Kind == HandleKind.MethodDefinition && IsWithin(_metadata.GetMethodDefinition((MethodDefinitionHandle)token).GetDeclaringType(), owner))
                {
                    pending.Push((MethodDefinitionHandle)token);
                }

                if (Called(token) is CalledMethod called)
                {
                    yield return called;
                }
            }
        }
    }

    /// <summary>The outermost types whose code calls, constructs with or takes a pointer to <paramref name="method"/>, but for the type it is on.</summary>
    /// <param name="parameters">How many it takes, for one overload of several.</param>
    public IEnumerable<string> Callers(CalledMethod method, int? parameters = null) =>
        _metadata.MethodDefinitions
            .Select(_metadata.GetMethodDefinition)
            .Where(caller => CompiledTestCode.MethodTokens(pe, caller).Any(token => Called(token) == method && (parameters is null || ParametersOf(token) == parameters)))
            .Select(caller => TypeName(caller.GetDeclaringType()).Split('/')[0])
            .Where(type => type != method.Type)
            .Distinct();

    private int ParametersOf(EntityHandle token)
    {
        BlobReader signature = _metadata.GetBlobReader(token.Kind switch
        {
            HandleKind.MethodDefinition => _metadata.GetMethodDefinition((MethodDefinitionHandle)token).Signature,
            HandleKind.MemberReference => _metadata.GetMemberReference((MemberReferenceHandle)token).Signature,
            _ => throw new InvalidOperationException("A generic method has no caller of interest here."),
        });
        if (signature.ReadSignatureHeader().IsGeneric)
        {
            signature.ReadCompressedInteger();
        }

        return signature.ReadCompressedInteger();
    }

    /// <summary>An async method's body is in a nested type the compiler names &lt;Method&gt;d__N, which the method only starts.</summary>
    private IEnumerable<MethodDefinitionHandle> StateMachineMethods(MethodDefinition method)
    {
        string prefix = "<" + _metadata.GetString(method.Name) + ">d";
        return _metadata.GetTypeDefinition(method.GetDeclaringType()).GetNestedTypes()
            .Where(nested => _metadata.GetString(_metadata.GetTypeDefinition(nested).Name).StartsWith(prefix, StringComparison.Ordinal))
            .SelectMany(nested => _metadata.GetTypeDefinition(nested).GetMethods());
    }

    private bool IsWithin(TypeDefinitionHandle type, TypeDefinitionHandle owner)
    {
        for (; !type.IsNil; type = _metadata.GetTypeDefinition(type).GetDeclaringType())
        {
            if (type == owner)
            {
                return true;
            }
        }

        return false;
    }

    private CalledMethod? Called(EntityHandle token) => token.Kind switch
    {
        HandleKind.MethodDefinition => Called((MethodDefinitionHandle)token),
        HandleKind.MemberReference => Called((MemberReferenceHandle)token),
        HandleKind.MethodSpecification => Called(_metadata.GetMethodSpecification((MethodSpecificationHandle)token).Method),
        _ => null,
    };

    private CalledMethod Called(MethodDefinitionHandle handle)
    {
        MethodDefinition method = _metadata.GetMethodDefinition(handle);
        return new CalledMethod(TypeName(method.GetDeclaringType()), _metadata.GetString(method.Name));
    }

    private CalledMethod? Called(MemberReferenceHandle handle)
    {
        MemberReference member = _metadata.GetMemberReference(handle);
        return TypeName(member.Parent) is string type ? new CalledMethod(type, _metadata.GetString(member.Name)) : null;
    }

    private IEnumerable<string> AttributeNames(CustomAttributeHandleCollection attributes) =>
        attributes.Select(handle => _metadata.GetCustomAttribute(handle).Constructor).Select(constructor => constructor.Kind switch
        {
            HandleKind.MethodDefinition => SimpleName(_metadata.GetMethodDefinition((MethodDefinitionHandle)constructor).GetDeclaringType()),
            HandleKind.MemberReference => SimpleName(_metadata.GetMemberReference((MemberReferenceHandle)constructor).Parent),
            _ => null,
        }).OfType<string>();

    private string? SimpleName(EntityHandle type) => type.Kind switch
    {
        HandleKind.TypeDefinition => _metadata.GetString(_metadata.GetTypeDefinition((TypeDefinitionHandle)type).Name),
        HandleKind.TypeReference => _metadata.GetString(_metadata.GetTypeReference((TypeReferenceHandle)type).Name),
        _ => null,
    };

    /// <summary>A type's full name, or null for a constructed generic type (no rig is one).</summary>
    private string? TypeName(EntityHandle type) => type.Kind switch
    {
        HandleKind.TypeDefinition => TypeName((TypeDefinitionHandle)type),
        HandleKind.TypeReference => TypeName((TypeReferenceHandle)type),
        _ => null,
    };

    private string TypeName(TypeDefinitionHandle handle)
    {
        TypeDefinition type = _metadata.GetTypeDefinition(handle);
        string name = _metadata.GetString(type.Name);
        return type.GetDeclaringType() is { IsNil: false } outer ? TypeName(outer) + "/" + name : Qualified(_metadata.GetString(type.Namespace), name);
    }

    private string TypeName(TypeReferenceHandle handle)
    {
        TypeReference type = _metadata.GetTypeReference(handle);
        string name = _metadata.GetString(type.Name);
        return type.ResolutionScope.Kind == HandleKind.TypeReference
            ? TypeName((TypeReferenceHandle)type.ResolutionScope) + "/" + name
            : Qualified(_metadata.GetString(type.Namespace), name);
    }

    private static string Qualified(string space, string name) => space.Length == 0 ? name : space + "." + name;
}
