using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace CorelMcp.Host
{
    /// <summary>
    /// CorelDRAW's object model as this PC's version has it: every type, member and constant, written as C# writes it,
    /// with Corel's own line about each. The signatures come from the interop assembly the code is compiled against,
    /// the lines, and the options of the export filters, from the type libraries in CorelDRAW's folder.
    /// </summary>
    internal sealed class ApiIndex
    {
        internal sealed class Entry
        {
            public string Type;
            public string Name;
            public string Signature;
            public string Help = "";
            public bool Constant;

            /// <summary>What a property gives, by its type's name; null for a method.</summary>
            public string Gives;

            /// <summary>Of an export filter: code reaches it as <c>dynamic</c>, and its constants as numbers.</summary>
            public bool Filter;

            public string[] Words;
        }

        private const int MostLines = 60;
        private const int MostFound = 25;

        /// <summary>So many in all where some are named just as asked: those that have the word in a longer name come after them.</summary>
        private const int MostBeside = 12;

        private const string FilterUse =
            "An export filter's options, set before it writes: dynamic f = doc.ExportEx(path, cdrDXF, cdrCurrentPage); " +
            "f.TextAsCurves = true; f.Finish(); Its constants go as numbers.\n";

        /// <summary>The object model of the CorelDRAW on this PC, read when it is first asked about (0.15 s).</summary>
        public static readonly Lazy<ApiIndex> Installed = new Lazy<ApiIndex>(() =>
        {
            var program = CorelInstall.ProgramPath(CorelInstall.ProgId);
            var libraries = program == null ? null : Path.Combine(Path.GetDirectoryName(program), "TypeLibs");
            return new ApiIndex(typeof(global::Corel.Interop.VGCore.Application).Assembly, libraries);
        });

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly ILookup<string, Entry> _byType;

        /// <summary>The object model of <paramref name="interop"/>, told of by the libraries of a folder.</summary>
        public ApiIndex(Assembly interop, string libraries)
        {
            var help = new Dictionary<string, string>(StringComparer.Ordinal);
            var filters = new List<Entry>();
            if (libraries != null && Directory.Exists(libraries))
                foreach (var file in Directory.GetFiles(libraries, "*.tlb"))
                    Read(file, help, filters);

            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (var type in interop.GetExportedTypes())
            {
                if (type.IsEnum) AddConstants(type);
                else if (type.IsInterface && !type.Name.Contains("Events")) AddMembers(type, help, known);
            }
            _entries.AddRange(filters.Where(entry => !known.Contains(entry.Type)));
            foreach (var entry in _entries)
                entry.Words = Words(entry.Constant ? entry.Name : entry.Type + " " + entry.Name).ToArray();
            _byType = _entries.ToLookup(entry => entry.Type, StringComparer.OrdinalIgnoreCase);
        }

        public int Count { get { return _entries.Count; } }

        // ------------------------------------------------------------ asking

        /// <summary>
        /// The answer to a query as lines of text: a type (all of it), <c>Type.Member</c>, or words of what is sought.
        /// </summary>
        public string Search(string query)
        {
            query = (query ?? "").Trim();
            foreach (var type in new[] { query, "I" + query })
                if (_byType.Contains(type)) return Whole(type);

            var words = Words(query).ToArray();
            if (words.Length == 0) return "Give a type (Layer), a member (Shape.CreateDropShadow) or words (drop shadow).";
            var found = _entries
                .Select(entry => new { entry, score = Score(entry, query, words) })
                .Where(one => one.score > 0)
                .OrderByDescending(one => one.score).ThenBy(one => one.entry.Type.Length)
                .ThenBy(one => one.entry.Name.Length).ToList();
            var exact = found.Select(one => one.entry).Where(entry => IsNamed(entry, query)).ToList();
            var types = exact.Count > 0 ? new string[0] : Types(words);
            if (found.Count == 0 && types.Length == 0)
                return "Nothing in CorelDRAW's object model matches '" + query + "'.";

            // Those that have every word, else those that have the most of them. A name of several words is one name; a single
            // word may be a part of the one that is meant (Overprint, and Shape.OverprintFill).
            var most = found.Count == 0 ? 0 : Math.Min(words.Length, found[0].score / Word);
            var best = found.Where(one => one.score / Word >= most).Select(one => one.entry).ToList();
            var isWhole = exact.Count > 0 && (words.Length > 1 || query.Contains("."));
            var shown = isWhole ? exact : best.Take(exact.Count > 0 ? Math.Max(exact.Count, MostBeside) : MostFound).ToList();
            var text = new StringBuilder();
            if (exact.Count == 0 && types.Length == 0 && most < words.Length)
                text.Append("Nothing has all of these words; nearest:\n");
            if (types.Length == 1 && _byType[types[0]].First().Constant) return Whole(types[0]);
            if (types.Length > 0)
                text.Append("Types: ").Append(string.Join(", ", types.Select(type => type + " (" + _byType[type].Count() +
                    (_byType[type].First().Constant ? " constants)" : " members)")))).Append('\n');
            foreach (var entry in shown.Where(entry => !entry.Constant)) Line(text, entry);
            foreach (var type in shown.Where(entry => entry.Constant).GroupBy(entry => entry.Type))
                text.Append(type.Key).Append(": ").Append(string.Join(", ", type.Select(e => e.Signature))).Append('\n');
            if (best.Count > shown.Count && !isWhole)
                text.Append(best.Count - shown.Count).Append(" more match: use more exact words, or ask for a type.\n");
            var asked = exact.Count > 0 ? exact : shown;
            if (asked.Count <= 4) Constants(text, asked);
            return text.ToString();
        }

        /// <summary>The types whose own names have every word.</summary>
        private string[] Types(string[] words)
        {
            return _byType
                .Where(type => words.All(word => Words(type.Key).Any(own => own.StartsWith(word, StringComparison.Ordinal))))
                .Select(type => type.Key).OrderBy(name => name.Length).Take(12).ToArray();
        }

        private string Whole(string type)
        {
            var entries = _byType[type].ToList();
            var text = new StringBuilder(entries[0].Filter ? FilterUse : "").Append(entries[0].Type);
            if (entries[0].Constant)
                return text.Append(": ").Append(string.Join(", ", entries.Select(e => e.Signature))).ToString();
            text.Append(", ").Append(entries.Count).Append(" members:\n");
            foreach (var entry in entries)
            {
                text.Append(entry.Signature);
                // A long type is a list to choose from; its members' lines come when one is asked for.
                if (entries.Count <= MostLines && entry.Help.Length > 0) text.Append(" // ").Append(entry.Help);
                text.Append('\n');
            }
            return text.ToString();
        }

        private static void Line(StringBuilder text, Entry entry)
        {
            text.Append(entry.Type).Append(": ").Append(entry.Signature);
            if (entry.Help.Length > 0) text.Append(" // ").Append(entry.Help);
            text.Append('\n');
        }

        /// <summary>The constants the shown members take: the next question, answered with this one.</summary>
        private void Constants(StringBuilder text, List<Entry> shown)
        {
            var named = shown.Where(entry => !entry.Constant)
                .SelectMany(entry => Regex.Matches(entry.Signature, @"\bc(dr|lr)\w+").Cast<Match>())
                .Select(match => match.Value).Distinct()
                .Where(name => _byType[name].Any(entry => entry.Constant)).ToList();
            foreach (var name in named)
                text.Append(name).Append(": ").Append(string.Join(", ", _byType[name].Take(80).Select(e => e.Signature)))
                    .Append('\n');
        }

        private static bool IsNamed(Entry entry, string query)
        {
            return string.Equals(entry.Name, query, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(entry.Type + "." + entry.Name, query, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>What each word that is there counts, before how well it is there.</summary>
        private const int Word = 1000;

        /// <summary>How many of the words are there; then where: in the name for much, only in Corel's line for little.</summary>
        private static int Score(Entry entry, string query, string[] words)
        {
            if (IsNamed(entry, query)) return Word * (words.Length + 1);
            var score = 0;
            foreach (var word in words)
            {
                var best = 0;
                foreach (var own in entry.Words)
                {
                    if (own == word) { best = 10; break; }
                    if (word.Length > 2 && own.StartsWith(word, StringComparison.Ordinal)) best = Math.Max(best, 6);
                    // "shapes" and "welding" for shape and weld
                    if (own.Length > 3 && word.Length - own.Length <= 3 && word.StartsWith(own, StringComparison.Ordinal))
                        best = Math.Max(best, 6);
                }
                if (best == 0 && word.Length > 2 &&
                    entry.Help.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0) best = 2;
                if (best > 0) score += Word + best;
            }
            return score;
        }

        /// <summary>"CreateDropShadow" and "drop-shadow" in words: create, drop, shadow.</summary>
        internal static IEnumerable<string> Words(string text)
        {
            foreach (Match match in Regex.Matches(text ?? "", @"[A-Z]+(?![a-z])|[A-Z]?[a-z]+|\d+"))
                yield return match.Value.ToLowerInvariant();
        }

        /// <summary>
        /// The names nearest to one that isn't there: of a type's members, or, with no type, of all constants.
        /// </summary>
        public string[] Near(string type, string name)
        {
            var own = Words(name).ToArray();
            return (type == null ? _entries.Where(entry => entry.Constant && !entry.Filter) : _byType[type])
                .Select(entry => new { entry.Name, far = Distance(entry.Name, name) - 2 * own.Count(
                    word => word.Length > 2 && Words(entry.Name).Contains(word)) })
                .Where(near => near.far <= Math.Max(2, name.Length / 4))
                .OrderBy(near => near.far).Select(near => near.Name).Distinct().Take(6).ToArray();
        }

        /// <summary>
        /// Where a name that a type doesn't have is one step further: a shape has no SubPaths, but its Curve has.
        /// </summary>
        public string[] Inside(string type, string name)
        {
            return _byType[type]
                .Where(own => own.Gives != null && own.Gives != type && own.Name != "Application" && own.Name != "Parent")
                .SelectMany(own => _byType[own.Gives].Where(entry =>
                    !entry.Constant && string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
                    .Select(entry => own.Name + "." + entry.Name))
                .Distinct().OrderBy(path => path.Length).Take(4).ToArray();
        }

        /// <summary>The number of an export filter's constant, whose name no code can use; null for any other name.</summary>
        public string NumberOf(string name)
        {
            var entry = _entries.FirstOrDefault(one => one.Filter && one.Constant && one.Name == name);
            return entry == null ? null : entry.Signature.Substring(name.Length + 3);
        }

        /// <summary>A member's signature; null when the type has none of that name.</summary>
        public string SignatureOf(string type, string name)
        {
            var entry = _byType[type].FirstOrDefault(one => one.Name == name);
            return entry == null ? null : entry.Signature;
        }

        /// <summary>How many letters to change, add or leave out to get from one name to the other, in any case.</summary>
        internal static int Distance(string one, string other)
        {
            one = one.ToLowerInvariant();
            other = other.ToLowerInvariant();
            var row = Enumerable.Range(0, other.Length + 1).ToArray();
            for (var i = 1; i <= one.Length; i++)
            {
                var corner = row[0];
                row[0] = i;
                for (var j = 1; j <= other.Length; j++)
                {
                    var above = row[j];
                    row[j] = Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (one[i - 1] == other[j - 1] ? 0 : 1));
                    corner = above;
                }
            }
            return row[other.Length];
        }

        // ------------------------------------------------------------ the interop assembly

        private void AddConstants(Type type)
        {
            foreach (var name in Enum.GetNames(type))
                _entries.Add(new Entry
                {
                    Type = type.Name,
                    Name = name,
                    Signature = name + " = " +
                        Convert.ToInt64(Enum.Parse(type, name)).ToString(CultureInfo.InvariantCulture),
                    Constant = true
                });
        }

        private void AddMembers(Type type, Dictionary<string, string> help, HashSet<string> known)
        {
            var name = Short(type.Name);
            // Each object has two interfaces, IVGShape with the members and Shape that only stands for it.
            if (!known.Add(name)) return;
            var accessors = new HashSet<MethodInfo>();
            foreach (var property in type.GetProperties())
            {
                foreach (var accessor in property.GetAccessors()) accessors.Add(accessor);
                Add(type, name, property.Name, Signature(property), help, Name(property.PropertyType));
            }
            foreach (var method in type.GetMethods())
                if (!accessors.Contains(method) && method.Name != "GetEnumerator")
                    Add(type, name, method.Name, Signature(method), help);
        }

        private void Add(Type type, string shown, string member, string signature, Dictionary<string, string> help,
            string gives = null)
        {
            string line;
            help.TryGetValue(type.Name + "." + member, out line);
            _entries.Add(new Entry { Type = shown, Name = member, Signature = signature, Help = line ?? "", Gives = gives });
        }

        internal static string Short(string name)
        {
            return name.StartsWith("IVG", StringComparison.Ordinal) ? name.Substring(3) : name;
        }

        /// <summary>A filter's interface without its I: no code names it, and people look for "DXFExport".</summary>
        private static string ShortFilter(string name)
        {
            return name.Length > 2 && name[0] == 'I' && char.IsUpper(name[1]) ? Short(name).TrimStart('I') : name;
        }

        private static string Signature(PropertyInfo property)
        {
            var index = property.GetIndexParameters();
            var name = index.Length == 0 ? property.Name : property.Name + "[" + List(index) + "]";
            return Name(property.PropertyType) + " " + name + " {" + (property.CanRead ? " get;" : "") +
                   (property.CanWrite ? " set;" : "") + " }";
        }

        private static string Signature(MethodInfo method)
        {
            return Name(method.ReturnType) + " " + method.Name + "(" + List(method.GetParameters()) + ")";
        }

        private static string List(ParameterInfo[] parameters)
        {
            return string.Join(", ", parameters.Select(parameter =>
            {
                var type = parameter.ParameterType;
                var text = (type.IsByRef ? (parameter.IsOut ? "out " : "ref ") : "") + Name(type) + " " + parameter.Name;
                if (!parameter.IsOptional) return text;
                var value = parameter.RawDefaultValue;
                if (value is DBNull || value is Missing) return "[" + text + "]";
                return text + " = " + Default(value, type);
            }));
        }

        private static string Default(object value, Type type)
        {
            if (value == null) return "null";
            if (type.IsEnum) return Enum.GetName(type, value) ?? value.ToString();
            if (value is bool) return (bool)value ? "true" : "false";
            if (value is string) return "\"" + value + "\"";
            return Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static string Name(Type type)
        {
            if (type.IsByRef) type = type.GetElementType();
            if (type.IsArray) return Name(type.GetElementType()) + "[]";
            if (type == typeof(void)) return "void";
            if (type == typeof(string)) return "string";
            if (type == typeof(bool)) return "bool";
            if (type == typeof(int)) return "int";
            if (type == typeof(double)) return "double";
            if (type == typeof(float)) return "float";
            if (type == typeof(object)) return "object";
            return Short(type.Name);
        }

        // ------------------------------------------------------------ the type libraries

        /// <summary>
        /// Corel's line about each member, by "Interface.Member"; and the members of what no interop assembly covers,
        /// the export filters' options, which code reaches as <c>dynamic</c>.
        /// </summary>
        private static void Read(string file, Dictionary<string, string> help, List<Entry> filters)
        {
            ComTypes.ITypeLib library;
            if (LoadTypeLibEx(file, 2, out library) != 0) return;
            var isFilter = Path.GetFileName(file).StartsWith("Filter", StringComparison.OrdinalIgnoreCase) ||
                           Path.GetFileName(file).StartsWith("CdrPDF", StringComparison.OrdinalIgnoreCase);
            for (var i = 0; i < library.GetTypeInfoCount(); i++)
            {
                ComTypes.ITypeInfo info;
                library.GetTypeInfo(i, out info);
                string type, _;
                int number;
                info.GetDocumentation(-1, out type, out _, out number, out _);
                Read(info, type, help, isFilter ? filters : null);
            }
        }

        private static void Read(ComTypes.ITypeInfo info, string type, Dictionary<string, string> help,
            List<Entry> filters)
        {
            IntPtr pointer;
            info.GetTypeAttr(out pointer);
            var about = Marshal.PtrToStructure<ComTypes.TYPEATTR>(pointer);
            info.ReleaseTypeAttr(pointer);
            if (about.typekind == ComTypes.TYPEKIND.TKIND_ENUM && filters != null)
            {
                for (var i = 0; i < about.cVars; i++) ReadConstant(info, i, type, filters);
                return;
            }
            if (about.typekind != ComTypes.TYPEKIND.TKIND_DISPATCH &&
                about.typekind != ComTypes.TYPEKIND.TKIND_INTERFACE) return;

            var added = new Dictionary<string, Entry>(StringComparer.Ordinal);
            for (var i = 0; i < about.cFuncs; i++)
            {
                info.GetFuncDesc(i, out pointer);
                var function = Marshal.PtrToStructure<ComTypes.FUNCDESC>(pointer);
                string name, line, _;
                int number;
                info.GetDocumentation(function.memid, out name, out line, out number, out _);
                var hidden = (function.wFuncFlags & 1) != 0; // IUnknown's and IDispatch's own
                if (!hidden && !string.IsNullOrWhiteSpace(line)) help[type + "." + name] = line.Trim();
                if (!hidden && filters != null) AddFilter(info, function, type, name, line, added, filters);
                info.ReleaseFuncDesc(pointer);
            }
        }

        private static void ReadConstant(ComTypes.ITypeInfo info, int index, string type, List<Entry> filters)
        {
            IntPtr pointer;
            info.GetVarDesc(index, out pointer);
            var variable = Marshal.PtrToStructure<ComTypes.VARDESC>(pointer);
            string name, _;
            int number;
            info.GetDocumentation(variable.memid, out name, out _, out number, out _);
            var value = Marshal.GetObjectForNativeVariant(variable.desc.lpvarValue);
            info.ReleaseVarDesc(pointer);
            filters.Add(new Entry
            {
                Type = type, Name = name, Signature = name + " = " + value, Constant = true, Filter = true
            });
        }

        private static void AddFilter(ComTypes.ITypeInfo info, ComTypes.FUNCDESC function, string type, string name,
            string line, Dictionary<string, Entry> added, List<Entry> filters)
        {
            var set = function.invkind == ComTypes.INVOKEKIND.INVOKE_PROPERTYPUT ||
                      function.invkind == ComTypes.INVOKEKIND.INVOKE_PROPERTYPUTREF;
            Entry entry;
            if (added.TryGetValue(name, out entry))
            {
                if (set && !entry.Signature.Contains("set;"))
                    entry.Signature = entry.Signature.Replace(" }", " set; }");
                return;
            }
            if (set) return; // its getter names its type
            var names = new string[function.cParams + 1];
            int count;
            info.GetNames(function.memid, names, names.Length, out count);
            var takes = new List<string>();
            for (var i = 0; i < function.cParams; i++)
            {
                var element = Marshal.PtrToStructure<ComTypes.ELEMDESC>(
                    function.lprgelemdescParam + i * Marshal.SizeOf<ComTypes.ELEMDESC>());
                takes.Add(TypeName(info, element.tdesc) + " " + (i + 1 < count ? names[i + 1] : "arg" + i));
            }
            var returns = TypeName(info, function.elemdescFunc.tdesc);
            entry = new Entry
            {
                Type = ShortFilter(type),
                Name = name,
                Filter = true,
                Help = (line ?? "").Trim(),
                Signature = function.invkind == ComTypes.INVOKEKIND.INVOKE_PROPERTYGET && takes.Count == 0
                    ? returns + " " + name + " { get; }"
                    : returns + " " + name + "(" + string.Join(", ", takes) + ")"
            };
            added[name] = entry;
            filters.Add(entry);
        }

        private static string TypeName(ComTypes.ITypeInfo info, ComTypes.TYPEDESC type)
        {
            switch ((VarEnum)type.vt)
            {
                case VarEnum.VT_VOID: return "void";
                case VarEnum.VT_BSTR: return "string";
                case VarEnum.VT_BOOL: return "bool";
                case VarEnum.VT_I2: return "short";
                case VarEnum.VT_I4:
                case VarEnum.VT_INT:
                case VarEnum.VT_UI4:
                case VarEnum.VT_UINT: return "int";
                case VarEnum.VT_R4: return "float";
                case VarEnum.VT_R8: return "double";
                case VarEnum.VT_PTR:
                    return TypeName(info, Marshal.PtrToStructure<ComTypes.TYPEDESC>(type.lpValue));
                case VarEnum.VT_USERDEFINED:
                    ComTypes.ITypeInfo named;
                    info.GetRefTypeInfo(unchecked((int)type.lpValue.ToInt64()), out named);
                    string name, _;
                    int number;
                    named.GetDocumentation(-1, out name, out _, out number, out _);
                    return Short(name);
                default: return "object";
            }
        }

        [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
        private static extern int LoadTypeLibEx(string file, int register, out ComTypes.ITypeLib library);
    }
}
