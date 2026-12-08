// Prints the public members of Avalonia types, to look an API up without guessing.
//   apidump T <TypeName> [more]     full member list of each type (simple or full name)
//   apidump F <text>                types whose name contains the text
//   apidump M <text>                members (of any type) whose name contains the text
using System.Reflection;

var asms = new[] {
    typeof(Avalonia.Application).Assembly, typeof(Avalonia.Controls.Window).Assembly, typeof(Avalonia.Visual).Assembly,
    typeof(Avalonia.Win32PlatformOptions).Assembly, typeof(Avalonia.Themes.Fluent.FluentTheme).Assembly,
    typeof(Avalonia.Headless.AvaloniaHeadlessPlatformExtensions).Assembly, typeof(Avalonia.SkiaApplicationExtensions).Assembly,
    typeof(Avalonia.Markup.Xaml.AvaloniaXamlLoader).Assembly,
}.Distinct().ToArray();
var types = asms.SelectMany(a => { try { return a.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null)!; } })
    .Where(t => t!.IsPublic || t.IsNestedPublic).ToArray();

string Sig(MemberInfo m) => m switch {
    PropertyInfo p => $"  prop {(p.GetMethod?.IsStatic == true ? "static " : "")}{Name(p.PropertyType)} {p.Name} {{{(p.CanRead ? " get;" : "")}{(p.SetMethod?.IsPublic == true ? " set;" : "")} }}",
    MethodInfo me => $"  {(me.IsStatic ? "static " : "")}{Name(me.ReturnType)} {me.Name}({string.Join(", ", me.GetParameters().Select(x => Name(x.ParameterType) + " " + x.Name))})",
    FieldInfo f => $"  field {(f.IsStatic ? "static " : "")}{Name(f.FieldType)} {f.Name}",
    EventInfo e => $"  event {Name(e.EventHandlerType!)} {e.Name}",
    ConstructorInfo c => $"  ctor({string.Join(", ", c.GetParameters().Select(x => Name(x.ParameterType) + " " + x.Name))})",
    _ => "  " + m
};
string Name(Type t) => t.IsGenericType ? t.Name.Split('`')[0] + "<" + string.Join(",", t.GetGenericArguments().Select(Name)) + ">" : t.Name;

if (args.Length < 2) return;
const BindingFlags Own = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
if (args[0] == "F") {
    foreach (var t in types.Where(t => t!.Name.Contains(args[1], StringComparison.OrdinalIgnoreCase)).OrderBy(t => t!.FullName))
        Console.WriteLine(t!.FullName + (t.IsEnum ? " = " + string.Join(",", Enum.GetNames(t)) : ""));
} else if (args[0] == "M") {
    foreach (var t in types.OrderBy(t => t!.FullName))
        foreach (var m in t!.GetMembers(Own).Where(m => m.Name.Contains(args[1], StringComparison.OrdinalIgnoreCase) && m is not MethodInfo { IsSpecialName: true }))
            Console.WriteLine(t.FullName + ":" + Sig(m));
} else {
    foreach (string want in args.Skip(1)) {
        foreach (var t in types.Where(t => t!.Name == want || t.FullName == want)) {
            Console.WriteLine("== " + t!.FullName + " : " + (t.BaseType?.Name ?? "") + (t.IsEnum ? " = " + string.Join(",", Enum.GetNames(t)) : ""));
            if (t.IsEnum) continue;
            foreach (var m in t.GetMembers(Own).Where(m => m is not MethodInfo { IsSpecialName: true }).OrderBy(m => m.MemberType).ThenBy(m => m.Name))
                Console.WriteLine(Sig(m));
        }
    }
}
