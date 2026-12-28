using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using OpenRH.API;

// Writes what a mod can use, from the API and its descriptions:
//   <out>/api-reference.md   for reading
//   <surface file>           one line per type and member, for packaging/docs.py to compare
if (args.Length != 3)
{
    Console.Error.WriteLine("Usage: OpenRH.ApiReference <docs-dir> <surface-file> <file with the types that are for OpenRH itself>");
    return 2;
}

var assembly = typeof(OpenRhModule).Assembly;
var descriptions = XDocument.Load(Path.ChangeExtension(assembly.Location, ".xml")).Descendants("member")
    .ToDictionary(m => m.Attribute("name")!.Value, m => m);
var internalTypes = File.ReadAllLines(args[2]).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToHashSet();

var types = assembly.GetExportedTypes().OrderBy(t => t.Namespace, StringComparer.Ordinal).ThenBy(Names.Simple, StringComparer.Ordinal).ToArray();
var surface = new List<string>();
var page = new StringBuilder();
page.Append("# API reference\n\n");
page.Append($"Everything in `OpenRH.API`, version {OpenRhVersion.CurrentString}. This page is made from the code, and your editor shows the same descriptions. To learn how the parts work together, read the guides first.\n");

foreach (var group in types.Where(t => !internalTypes.Contains(Names.Simple(t))).GroupBy(t => t.Namespace))
{
    page.Append($"\n## {group.Key}\n");
    foreach (var type in group)
    {
        WriteType(type);
    }
}

page.Append("\n## For OpenRH itself\n\nThese are public because OpenRH's own parts and its tools share them. A mod does not need them.\n\n| Type | What it is |\n| --- | --- |\n");
foreach (var type in types.Where(t => internalTypes.Contains(Names.Simple(t))))
{
    page.Append($"| `{Names.Simple(type)}` | {Summary(Ids.Of(type)).Replace("|", "\\|")} |\n");
    Members(type).ToList().ForEach(m => surface.Add(Line(type, m)));
    surface.Add($"{type.FullName} : {Names.Declaration(type)}");
}

var unknown = internalTypes.Except(types.Select(Names.Simple)).ToArray();
if (unknown.Length > 0)
{
    Console.Error.WriteLine($"No such type: {string.Join(", ", unknown)}");
    return 1;
}

File.WriteAllText(Path.Combine(args[0], "api-reference.md"), page.ToString());
File.WriteAllText(args[1], string.Join("\n", surface.OrderBy(l => l, StringComparer.Ordinal)) + "\n");
return 0;

void WriteType(Type type)
{
    surface.Add($"{type.FullName} : {Names.Declaration(type)}{Leaving(type)}");
    page.Append($"\n### {Names.Simple(type)}\n\n`{Names.Declaration(type)}`\n\n{LeavingNote(type)}{Summary(Ids.Of(type))}\n");
    var members = Members(type).ToArray();
    foreach (var member in members)
    {
        surface.Add(Line(type, member));
    }

    if (members.Length > 0)
    {
        page.Append("\n| Member | What it does |\n| --- | --- |\n");
        foreach (var member in members)
        {
            var text = Summary(Ids.Of(member));
            if (text.Length == 0 && member is PropertyInfo)
            {
                text = Parameter(type, member.Name); // the parts of a record are described on the record
            }

            page.Append($"| `{Names.Signature(member).Replace("|", "\\|")}` | {(LeavingNote(member) + text).Replace("\n", " ").Replace("|", "\\|")} |\n");
        }
    }
}

static string Line(Type type, MemberInfo member) => $"{type.FullName}.{Names.Signature(member)}{Leaving(member)}";
static string Leaving(MemberInfo member) => member.IsDefined(typeof(ObsoleteAttribute)) ? "  [going away]" : "";
static string LeavingNote(MemberInfo member) =>
    member.GetCustomAttribute<ObsoleteAttribute>() is { } o ? $"**Going away.** {o.Message} " : "";

static IEnumerable<MemberInfo> Members(Type type)
{
    const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    var isRecord = type.GetMethod("<Clone>$") is not null;
    return type.GetMembers(flags | BindingFlags.NonPublic)
        .Where(m => m switch
        {
            Type => false,
            FieldInfo f => f.IsPublic && !f.IsSpecialName,
            PropertyInfo p => p.GetMethod?.IsPublic == true,
            EventInfo e => e.AddMethod!.IsPublic,
            ConstructorInfo c => c.IsPublic && !type.IsAbstract,
            MethodInfo m2 => (m2.IsPublic || m2.IsFamily) && !m2.IsSpecialName && !m2.IsDefined(typeof(CompilerGeneratedAttribute))
                && !(isRecord && m2.Name is "ToString" or "Deconstruct" or "Equals" or "GetHashCode" or "PrintMembers"),
            _ => false
        })
        .OrderBy(m => m switch { ConstructorInfo => 0, FieldInfo => 1, PropertyInfo => 2, EventInfo => 3, _ => 4 })
        .ThenBy(m => m.MetadataToken);
}

string Summary(string id)
{
    if (!descriptions.TryGetValue(id, out var member))
    {
        return "";
    }

    if (member.Element("inheritdoc") is not null)
    {
        var name = Regex.Match(id, @"\.([A-Za-z]+)(\(|$)").Groups[1].Value;
        return descriptions.Where(d => d.Key != id && Regex.IsMatch(d.Key, $@"\.I[A-Za-z]+\.{name}(\(|$)")).Select(d => Summary(d.Key)).FirstOrDefault() ?? "";
    }

    return Plain(member.Element("summary"));
}

string Parameter(Type type, string name) =>
    descriptions.TryGetValue(Ids.Of(type), out var member)
        ? Plain(member.Elements("param").FirstOrDefault(p => p.Attribute("name")?.Value == name))
        : "";

static string Plain(XElement? element)
{
    if (element is null)
    {
        return "";
    }

    var text = string.Concat(element.Nodes().Select(node => node switch
    {
        XElement e when e.Name == "c" => $"`{e.Value}`",
        XElement e when e.Attribute("cref") is { } cref => $"`{Short(cref.Value)}`",
        XElement e when e.Attribute("name") is { } name => $"`{name.Value}`",
        XElement e => e.Value,
        _ => node.ToString().Replace("&lt;", "<").Replace("&gt;", ">").Replace("&amp;", "&")
    }));
    return Regex.Replace(text, @"\s+", " ").Trim();
}

// "M:OpenRH.API.Overlay.RhKeyCombo.TryParse(...)" becomes "RhKeyCombo.TryParse", and a type its bare name.
static string Short(string cref)
{
    var parts = Regex.Replace(cref[2..], @"\(.*$|`+\d+", "").Split('.');
    return string.Join(".", parts.TakeLast(cref[0] == 'T' ? 1 : 2));
}

/// <summary>The names the compiler gives to entries of the description file.</summary>
internal static class Ids
{
    public static string Of(MemberInfo member) => member switch
    {
        Type t => $"T:{t.FullName}",
        FieldInfo f => $"F:{f.DeclaringType!.FullName}.{f.Name}",
        PropertyInfo p => $"P:{p.DeclaringType!.FullName}.{p.Name}",
        EventInfo e => $"E:{e.DeclaringType!.FullName}.{e.Name}",
        MethodBase m => $"M:{m.DeclaringType!.FullName}.{(m.IsConstructor ? "#ctor" : m.Name)}{Arity(m)}{Parameters(m)}",
        _ => ""
    };

    private static string Arity(MethodBase m) => m.IsGenericMethod ? $"``{m.GetGenericArguments().Length}" : "";

    private static string Parameters(MethodBase m)
    {
        var list = m.GetParameters();
        return list.Length == 0 ? "" : $"({string.Join(",", list.Select(p => Name(p.ParameterType)))})";
    }

    private static string Name(Type t)
    {
        if (t.IsByRef) return Name(t.GetElementType()!) + "@";
        if (t.IsArray) return Name(t.GetElementType()!) + "[]";
        if (t.IsGenericParameter) return (t.DeclaringMethod is null ? "`" : "``") + t.GenericParameterPosition;
        if (!t.IsGenericType) return t.FullName!.Replace('+', '.');
        var definition = t.GetGenericTypeDefinition().FullName!;
        return $"{definition[..definition.IndexOf('`')]}{{{string.Join(",", t.GetGenericArguments().Select(Name))}}}";
    }
}

/// <summary>Types and members as they are written in C#.</summary>
internal static class Names
{
    private static readonly NullabilityInfoContext Nulls = new();
    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(void)] = "void", [typeof(bool)] = "bool", [typeof(int)] = "int", [typeof(long)] = "long",
        [typeof(float)] = "float", [typeof(string)] = "string", [typeof(object)] = "object", [typeof(byte)] = "byte"
    };

    public static string Simple(Type t) => t.IsGenericType
        ? $"{t.Name[..t.Name.IndexOf('`')]}<{string.Join(", ", t.GetGenericArguments().Select(a => a.Name))}>"
        : t.Name;

    public static string Declaration(Type t)
    {
        var kind = t.IsEnum ? "enum" : t.IsInterface ? "interface"
            : t.GetMethod("<Clone>$") is not null ? "record"
            : t.IsAbstract && t.IsSealed ? "static class" : t.IsAbstract ? "abstract class" : "class";
        var bases = new List<string>();
        if (t.IsClass && t.BaseType != typeof(object)) bases.Add(Simple(t.BaseType!));
        bases.AddRange(t.GetInterfaces().Where(i => i.Assembly == t.Assembly).Select(Simple));
        return $"{kind} {Simple(t)}{(bases.Count > 0 ? " : " + string.Join(", ", bases) : "")}";
    }

    public static string Signature(MemberInfo member)
    {
        switch (member)
        {
            case FieldInfo f when f.DeclaringType!.IsEnum:
                return f.Name;
            case FieldInfo f:
                return $"{(f.IsLiteral ? "const " : "static ")}{Of(f.FieldType)} {f.Name}";
            case PropertyInfo p:
                var set = p.SetMethod is { IsPublic: true } s
                    ? s.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) ? " init;" : " set;"
                    : "";
                return $"{(p.GetMethod!.IsStatic ? "static " : "")}{Of(p.PropertyType, Nulls.Create(p))} {p.Name} {{ get;{set} }}";
            case EventInfo e:
                return $"event {Of(e.EventHandlerType!)} {e.Name}";
            case ConstructorInfo c:
                return $"new {Simple(c.DeclaringType!)}({Parameters(c)})";
            case MethodInfo m:
                var generic = m.IsGenericMethod ? $"<{string.Join(", ", m.GetGenericArguments().Select(a => a.Name))}>" : "";
                return $"{(m.IsStatic ? "static " : "")}{(m.IsVirtual && m.DeclaringType!.IsAbstract && !m.DeclaringType.IsInterface ? "virtual " : "")}{Of(m.ReturnType, Nulls.Create(m.ReturnParameter))} {m.Name}{generic}({Parameters(m)})";
            default:
                return member.Name;
        }
    }

    private static string Parameters(MethodBase m) => string.Join(", ", m.GetParameters().Select(p =>
    {
        var prefix = p.IsOut ? "out " : p.ParameterType.IsByRef ? "ref " : p.IsDefined(typeof(ParamArrayAttribute)) ? "params " : "";
        var type = p.ParameterType.IsByRef ? p.ParameterType.GetElementType()! : p.ParameterType;
        return $"{prefix}{Of(type, Nulls.Create(p))} {p.Name}{(p.HasDefaultValue ? " = " + Value(p) : "")}";
    }));

    private static string Value(ParameterInfo p) => p.DefaultValue switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        string s => $"\"{s}\"",
        float f => f.ToString(System.Globalization.CultureInfo.InvariantCulture) + "f",
        var v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)!
    };

    private static string Of(Type t, NullabilityInfo? info = null)
    {
        if (Nullable.GetUnderlyingType(t) is { } inner) return Of(inner) + "?";
        var mark = info?.ReadState == NullabilityState.Nullable && !t.IsValueType && !t.IsGenericParameter ? "?" : "";
        if (Keywords.TryGetValue(t, out var word)) return word + mark;
        if (t.IsArray) return $"{Of(t.GetElementType()!, info?.ElementType)}[]{mark}";
        if (!t.IsGenericType) return t.Name + mark;
        var parts = t.GetGenericArguments().Select((a, i) => Of(a, info?.GenericTypeArguments.ElementAtOrDefault(i)));
        return t.Name.StartsWith("ValueTuple`", StringComparison.Ordinal)
            ? $"({string.Join(", ", parts)})"
            : $"{t.Name[..t.Name.IndexOf('`')]}<{string.Join(", ", parts)}>{mark}";
    }
}
