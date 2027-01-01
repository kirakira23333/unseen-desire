using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using BindingFlags = System.Reflection.BindingFlags;
using MethodDefinition = AsmResolver.DotNet.MethodDefinition;
using ModuleDefinition = AsmResolver.DotNet.ModuleDefinition;
using TypeDefinition = AsmResolver.DotNet.TypeDefinition;

var original = ModuleDefinition.FromFile(args[0]);
var local = ModuleDefinition.FromFile(args[1]);
var target = original.GetAllTypes().ToDictionary(t => t.FullName);
var members = new Dictionary<IMemberDescriptor, IMemberDescriptor>();

// Match source files to their types, including partial classes and compiler-generated nested types.
using var symbols = MetadataReaderProvider.FromPortablePdbStream(File.OpenRead(Path.ChangeExtension(args[1], ".pdb")));
var pdb = symbols.GetMetadataReader();
var files = args.Skip(4).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
var roots = new HashSet<TypeDefinition>();
foreach (var type in local.GetAllTypes())
{
    foreach (var method in type.Methods)
    {
        var info = pdb.GetMethodDebugInformation(MetadataTokens.MethodDebugInformationHandle((int)method.MetadataToken.Rid));
        if (info.Document.IsNil || !files.Contains(pdb.GetString(pdb.GetDocument(info.Document).Name))) continue;
        var root = type;
        while (root.DeclaringType != null) root = root.DeclaringType;
        roots.Add(root);
        break;
    }

    if (!target.TryGetValue(type.FullName, out var dest)) continue;
    members[type] = dest;
    var methods = dest.Methods.ToDictionary(m => m.FullName);
    var fields = dest.Fields.ToDictionary(f => f.FullName);
    foreach (var m in type.Methods)
        if (methods.TryGetValue(m.FullName, out var match)) members[m] = match;
    foreach (var f in type.Fields)
        if (fields.TryGetValue(f.FullName, out var match)) members[f] = match;
}
if (roots.Count == 0) throw new InvalidDataException("没有找到对应的源码变更。");

// References to existing members must resolve inside the release DLL.
var cloner = new MemberCloner(original, context =>
{
    foreach (var (from, to) in members)
        context.ClonedMembers[from] = to;
    return new CloneContextAwareReferenceImporter(context);
});
var updates = new List<MethodDefinition>();
IEnumerable<MethodDefinition> Methods(TypeDefinition type) =>
    type.Methods.Concat(type.NestedTypes.SelectMany(Methods)).Where(m => m.CilMethodBody != null);

void Include(TypeDefinition type)
{
    if (!target.TryGetValue(type.FullName, out var dest))
    {
        cloner.Include(type);
        updates.AddRange(Methods(type));
        return;
    }

    foreach (var nested in type.NestedTypes) Include(nested);
    foreach (var field in type.Fields.Where(f => !members.ContainsKey(f))) cloner.Include(field);
    foreach (var method in type.Methods.Where(m => m.CilMethodBody != null))
    {
        cloner.Include(method);
        updates.Add(method);
    }

    var keep = type.Methods.Select(m => m.FullName).Concat(type.Fields.Select(f => f.FullName)).ToHashSet();
    foreach (var field in dest.Fields.Where(f => !keep.Contains(f.FullName)).ToArray()) dest.Fields.Remove(field);
    foreach (var method in dest.Methods.Where(m => !keep.Contains(m.FullName)).ToArray()) dest.Methods.Remove(method);
}
foreach (var type in roots) Include(type);
var result = cloner.Clone();
foreach (var type in roots.Where(t => !members.ContainsKey(t))) original.TopLevelTypes.Add(result.GetClonedMember(type));

// Keep existing call sites and property accessors bound to the same definitions.
var replaced = updates.Where(m => members.ContainsKey(m)).ToDictionary(m => result.GetClonedMember(m), m => (MethodDefinition)members[m]);
foreach (var m in updates)
{
    foreach (var instruction in result.GetClonedMember(m).CilMethodBody!.Instructions)
        if (instruction.Operand is MethodDefinition call && replaced.TryGetValue(call, out var existing)) instruction.Operand = existing;
}
foreach (var (copy, existing) in replaced)
{
    var body = copy.CilMethodBody;
    copy.CilMethodBody = null;
    existing.CilMethodBody = body;
    copy.DeclaringType!.Methods.Remove(copy);
}
original.Write(args[2]);

// Prepare the merged methods without starting the mod or invoking game code.
var mods = args[3];
string[] libraries = [Path.GetDirectoryName(args[1])!, Path.GetDirectoryName(mods)!,
    Path.Combine(mods, "p5rpc.lib"), Path.Combine(mods, "crifs.v2.hook", "x64"),
    Path.Combine(mods, "Reloaded.Universal.Localisation.Framework")];
var loader = AssemblyLoadContext.Default;
loader.Resolving += (_, name) =>
{
    var file = libraries.Select(dir => Path.Combine(dir, name.Name + ".dll")).FirstOrDefault(File.Exists);
    return file == null ? null : loader.LoadFromAssemblyPath(file);
};
using var stream = File.OpenRead(args[2]);
var assembly = loader.LoadFromStream(stream);
const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
int Prepare(Type type)
{
    int count = 0;
    foreach (var method in type.GetConstructors(flags).Cast<System.Reflection.MethodBase>().Concat(type.GetMethods(flags)))
    {
        if (method.ContainsGenericParameters || method.GetMethodBody() == null) continue;
        RuntimeHelpers.PrepareMethod(method.MethodHandle);
        count++;
    }
    return count + type.GetNestedTypes(flags).Sum(Prepare);
}
int checkedMethods = roots.Sum(type => Prepare(assembly.GetType(type.FullName, true)!));
Console.WriteLine($"合并 {string.Join("、", roots.Select(t => t.Name))}，通过 {checkedMethods} 个方法的 JIT 检查。");
