using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Text;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>
    /// A CorelDRAW that isn't there: objects of its object model that keep what they are given, answer what a test
    /// tells them to, and write down every call. Enough to run code against without CorelDRAW.
    /// </summary>
    internal sealed class FakeCorel
    {
        /// <summary>Every method called and every property set, in order: "doc.BeginCommandGroup(Claude)".</summary>
        public readonly List<string> Calls = new List<string>();

        public readonly List<corel.Shape> Shapes = new List<corel.Shape>();

        /// <summary>What is selected in <see cref="Doc"/>.</summary>
        public readonly List<corel.Shape> Selected = new List<corel.Shape>();

        /// <summary>The documents open in it.</summary>
        public readonly List<corel.Document> Open = new List<corel.Document>();

        /// <summary>What a path opens as, and what a new document is.</summary>
        public Func<string, corel.Document> Opens;
        public Func<corel.Document> Creates;

        /// <summary>What an export of <see cref="Touchy"/> writes at a path: a whole file of its kind.</summary>
        public Func<string, byte[]> Writes = path =>
        {
            switch (Path.GetExtension(path))
            {
                case ".dxf": return Encoding.ASCII.GetBytes("0\nEOF\n");
                case ".pdf": return Encoding.ASCII.GetBytes("%PDF-1.7\n%%EOF\n");
                case ".svg": return Encoding.ASCII.GetBytes("<svg></svg>");
                default: return Encoding.ASCII.GetBytes("PNG IDAT IEND....");
            }
        };

        /// <summary>What a whole drawing's file holds: the end of a ZIP.</summary>
        public const string Drawing = "a drawing PK\u0005\u0006..................";

        /// <summary>A drawing's file that says which version of CorelDRAW it is for, as theirs do.</summary>
        public static byte[] DrawingFor(int version)
        {
            var said = BitConverter.GetBytes((ushort)(version * 100));
            // Up to X5 the number alone, since X6 after a place and a length of its own.
            var holds = version < 16 ? said
                : new byte[] { 0xff, 0xff, 0xff, 0xff, 2, 0, 0, 0 }.Concat(said).Concat(new byte[6]).ToArray();
            var root = Encoding.ASCII.GetBytes("RIFF....CDR").Concat(new[] { (byte)'?' })
                .Concat(Encoding.ASCII.GetBytes("vrsn")).Concat(BitConverter.GetBytes(holds.Length)).Concat(holds)
                .Concat(new byte[400]).ToArray();
            if (version < 14) return root;
            using (var file = new MemoryStream())
            {
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
                {
                    zip.CreateEntry("mimetype").Open().Dispose();
                    using (var content = zip.CreateEntry(version < 16 ? "content/riffData.cdr" : "content/root.dat").Open())
                        content.Write(root, 0, root.Length);
                }
                return file.ToArray();
            }
        }

        /// <summary>What a member of one of its objects answers before all else, by its name: "page.get_GuidesLayer".</summary>
        public readonly Dictionary<string, Func<object[], object>> Answers = new Dictionary<string, Func<object[], object>>();

        /// <summary>
        /// Whether what nobody answers for is there all the same, an object called after the way to it: "shape1.Fill". Else
        /// it is nothing.
        /// </summary>
        public bool IsDeep;

        /// <summary>The font a text gets when none is named.</summary>
        public string UsualFont = "Arial";

        public readonly corel.Application App;
        public readonly corel.Document Doc;

        /// <summary>The layers of its page; the first holds <see cref="Shapes"/>.</summary>
        public corel.Layer[] Layers;

        /// <summary>The master page of every document.</summary>
        public corel.Page Master;

        /// <summary>The drawing's own palette, the palettes loaded, and the folder CorelDRAW is in.</summary>
        public corel.Palette Own;
        public readonly List<corel.Palette> Palettes = new List<corel.Palette>();
        public string Setup = @"Z:\nowhere";

        /// <summary>The paths of the last curve that was drawn, point by point.</summary>
        public readonly List<List<(double x, double y)>> Drawn = new List<List<(double x, double y)>>();

        /// <summary>What importing a file into that layer does, and what a new range of shapes is.</summary>
        public Action<string> Imports = _ => { };
        public Func<List<corel.Shape>, corel.ShapeRange> Ranges;

        public FakeCorel(bool open = true)
        {
            var shapes = Holding(Shapes);
            Master = Page("Master Page", 210, 297);
            var layer = Make<corel.Layer>("layer",
                ("get_Name", _ => "Layer 1"),
                ("get_Shapes", _ => shapes), ("get_Visible", _ => true), ("get_Printable", _ => true),
                ("Import", given => { Imports((string)given[0]); return null; }),
                ("CreateRectangle2", given => Shape(corel.cdrShapeType.cdrRectangleShape,
                    (double)given[0], (double)given[1], (double)given[2], (double)given[3])),
                ("CreateArtisticText", given => Text((double)given[0], (double)given[1], (string)given[5])),
                ("CreateCurve", _ => Shape(corel.cdrShapeType.cdrCurveShape, 0, 0, 1, 1, null,
                    ("get_Fill", none => Make<corel.Fill>("fill")), ("get_Outline", none => Make<corel.Outline>("outline")))));
            Layers = new[] { layer };
            var layers = Make<corel.Layers>("layers",
                ("get_Count", _ => Layers.Length), ("get_Item", given => Layers[Convert.ToInt32(given[0]) - 1]),
                ("Find", given => Layers.FirstOrDefault(one => one.Name == (string)given[0])),
                ("GetEnumerator", _ => ((IEnumerable)Layers).GetEnumerator()));
            var area = Make<corel.Rect>("page area", ("get_Width", _ => 210.0), ("get_Height", _ => 297.0));
            var page = Make<corel.Page>("page",
                ("get_Name", _ => "Page 1"), ("get_Index", _ => 1), ("get_SizeWidth", _ => 210.0),
                ("get_SizeHeight", _ => 297.0), ("get_Shapes", _ => shapes), ("get_ActiveLayer", _ => layer),
                ("get_Layers", _ => layers), ("get_AllLayers", _ => layers), ("get_BoundingBox", _ => area), ("get_RightX", _ => 210.0), ("get_TopY", _ => 297.0));
            var pages = Make<corel.Pages>("pages", ("get_Count", _ => 1), ("get_Item", _ => page));
            var palettes = Make<corel.PaletteManager>("palettes",
                ("get_PaletteCount", _ => Palettes.Count), ("GetPalette", given => Palettes[Convert.ToInt32(given[0]) - 1]),
                ("LoadPalette", given => Loaded((string)given[0])));
            Doc = Document("doc", "", "Untitled-1", ("get_Palette", _ => Own),
                ("get_ActivePage", _ => page), ("get_ActiveLayer", _ => layer), ("get_Pages", _ => pages),
                ("get_SelectionRange", _ => Range(Selected)), ("ClearSelection", _ => { Selected.Clear(); return null; }));
            if (open) Open.Add(Doc);
            var documents = Make<corel.Documents>("documents",
                ("get_Count", _ => Open.Count), ("get_Item", given => Open[Convert.ToInt32(given[0]) - 1]));
            App = Make<corel.Application>("app",
                ("get_ActiveDocument", _ => Open.FirstOrDefault()), ("get_Documents", _ => documents),
                ("get_ActiveShape", _ => Shapes.LastOrDefault()), ("get_PaletteManager", _ => palettes),
                ("get_SetupPath", _ => Setup), ("get_UserDataPath", _ => Path.Combine(Setup, "mine")),
                ("OpenDocument", given => First(Opens((string)given[0]))),
                ("CreateDocument", _ => First(Creates())),
                ("CreateStructExportOptions", _ => Make<corel.StructExportOptions>("options")),
                ("CreateStructSaveAsOptions", _ => Make<corel.StructSaveAsOptions>("copy")),
                ("CreateShapeRange", _ => Ranges(new List<corel.Shape>())), ("CreateCurve", _ => Curve()),
                ("CreateGrayColor", _ => Make<corel.Color>("color")), ("CreateRGBColor", _ => Make<corel.Color>("color")),
                ("CreateCMYKColor", _ => Make<corel.Color>("color")), ("get_VersionMajor", _ => 25));
            Ranges = shapesOf => Range(shapesOf);
        }

        /// <summary>A palette of spot colours with these names; one that is only mixed of the usual inks begins with "=".</summary>
        public corel.Palette Palette(string name, params string[] colors)
        {
            corel.Palette palette = null;
            return palette = Make<corel.Palette>("palette " + name, ("get_Name", _ => name), ("get_ColorCount", _ => colors.Length),
                ("FindColor", given => Array.FindIndex(colors, one => one.TrimStart('=') == (string)given[0]) + 1),
                ("get_Color", given => Color(colors[(int)given[0] - 1], palette)));
        }

        public corel.Color Color(string name, corel.Palette palette = null)
        {
            return Make<corel.Color>(name, ("get_IsSpot", _ => name[0] != '='), ("get_Palette", _ => palette),
                ("get_SpotColorName", _ => name[0] == '=' ? throw new InvalidOperationException("no spot colour") : name));
        }

        /// <summary>A palette's file as CorelDRAW loads it.</summary>
        private corel.Palette Loaded(string file)
        {
            var written = System.Xml.Linq.XElement.Load(file);
            var made = Palette((string)written.Attribute("name"),
                written.Element("colors").Element("page").Elements("color").Select(one => (string)one.Attribute("name")).ToArray());
            Palettes.Add(made);
            return made;
        }

        /// <summary>Shapes as CorelDRAW hands them out together, with what these answer besides.</summary>
        public corel.ShapeRange Range(List<corel.Shape> shapes, params (string member, Func<object[], object> answer)[] answers)
        {
            return Make<corel.ShapeRange>("range", new (string, Func<object[], object>)[]
            {
                ("get_Count", _ => shapes.Count), ("get_Item", given => shapes[Convert.ToInt32(given[0]) - 1]),
                ("Add", given => { shapes.Add((corel.Shape)given[0]); return null; }),
                ("CreateSelection", _ => { Selected.Clear(); Selected.AddRange(shapes); return null; }),
                ("get_LeftX", _ => shapes.Min(one => one.LeftX)), ("get_BottomY", _ => shapes.Min(one => one.BottomY)),
                ("get_SizeWidth", _ => shapes.Max(one => one.RightX) - shapes.Min(one => one.LeftX)),
                ("get_SizeHeight", _ => shapes.Max(one => one.TopY) - shapes.Min(one => one.BottomY))
            }.Concat(answers).ToArray());
        }

        /// <summary>Whether shapes are found by a query, as CorelDRAW finds its frames.</summary>
        public bool Queries = true;

        /// <summary>
        /// What a layer, a group or a frame holds. It is looked through as CorelDRAW does it: into groups, not into frames.
        /// </summary>
        public corel.Shapes Holding(IList<corel.Shape> shapes)
        {
            IEnumerable<corel.Shape> Deep(IEnumerable<corel.Shape> among) => among.SelectMany(one =>
                new[] { one }.Concat(one.Type == corel.cdrShapeType.cdrGroupShape ? Deep(one.Shapes.Cast<corel.Shape>()) : new corel.Shape[0]));
            return Make<corel.Shapes>("shapes",
                ("get_Count", _ => shapes.Count), ("get_Item", given => shapes[Convert.ToInt32(given[0]) - 1]),
                ("GetEnumerator", _ => ((IEnumerable)shapes).GetEnumerator()),
                ("FindShapes", given =>
                {
                    var (type, query) = ((corel.cdrShapeType)given[1], (string)given[3]);
                    if (query != null && !(Queries && query == "!@com.powerclip.IsNull")) throw new ArgumentException("Syntax error");
                    return Range(Deep(shapes).Where(one => (type == corel.cdrShapeType.cdrNoShape || one.Type == type) &&
                                                           (query == null || one.PowerClip != null)).ToList());
                }));
        }

        /// <summary>A page of this size, in the document's unit, and what is on it.</summary>
        public corel.Page Page(string name, double width, double height, params corel.Shape[] shapes)
        {
            return Page(name, width, height, new[] { Layer("Layer 1", true, true, shapes) });
        }

        /// <summary>A layer that is seen on the screen or not, and goes out with its page or not.</summary>
        public corel.Layer Layer(string name, bool visible, bool printable, params corel.Shape[] shapes)
        {
            return Make<corel.Layer>("layer", ("get_Name", _ => name), ("get_Visible", _ => visible), ("get_Printable", _ => printable),
                ("get_Shapes", _ => Holding(shapes)));
        }

        public corel.Page Page(string name, double width, double height, corel.Layer[] all)
        {
            var layers = Make<corel.Layers>("layers", ("GetEnumerator", _ => ((IEnumerable)all).GetEnumerator()));
            return Make<corel.Page>("page", ("get_Name", _ => name), ("get_SizeWidth", _ => width), ("get_RightX", _ => width),
                ("get_SizeHeight", _ => height), ("get_TopY", _ => height), ("get_Layers", _ => layers), ("get_AllLayers", _ => layers),
                ("get_Shapes", _ => Holding(all.SelectMany(one => one.Shapes.Cast<corel.Shape>()).ToList())));
        }

        /// <summary>A shape that shows of these what lies in it, or a group of them.</summary>
        public corel.Shape Frame(params corel.Shape[] shapes)
        {
            var frame = Make<corel.PowerClip>("frame", ("get_Shapes", _ => Holding(shapes)));
            return Rectangle(0, 0, 10, 10, ("get_PowerClip", _ => frame));
        }

        public corel.Shape Group(params corel.Shape[] shapes)
        {
            return Shape(corel.cdrShapeType.cdrGroupShape, 0, 0, 10, 10, null, ("get_Shapes", _ => Holding(shapes)));
        }

        private corel.Document First(corel.Document doc)
        {
            Open.Insert(0, doc);
            return doc;
        }

        /// <summary>A document with a file in that folder, or with none yet; saved as another, it has that one.</summary>
        public corel.Document Document(string called, string folder, string name,
            params (string member, Func<object[], object> answer)[] answers)
        {
            return Document(called, folder, name, false, answers);
        }

        /// <summary>One with changes that no file has yet.</summary>
        public corel.Document Changed(string called, string folder, string name,
            params (string member, Func<object[], object> answer)[] answers)
        {
            return Document(called, folder, name, true, answers);
        }

        /// <summary>
        /// One that says it was changed whatever is set in it, its unit and its PDF settings too, and that its exports
        /// leave in inches: as CorelDRAW's own may be.
        /// </summary>
        public corel.Document Touchy(string called, string folder, string name, bool changed)
        {
            corel.Document made = null;
            var unit = corel.cdrUnit.cdrMillimeter;
            object Touch(object _ = null)
            {
                made.Dirty = true;
                return null;
            }
            object Export(object[] given)
            {
                File.WriteAllBytes((string)given[0], Writes((string)given[0]));
                unit = corel.cdrUnit.cdrInch;
                return Touch();
            }
            var settings = Make<corel.PDFVBASettings>(called + " pdf", ("set_*", Touch));
            return made = Document(called, folder, name, changed, new (string, Func<object[], object>)[]
            {
                ("get_Unit", _ => unit), ("set_Unit", given => { unit = (corel.cdrUnit)given[0]; return Touch(); }),
                ("get_ActivePage", _ => Doc.ActivePage), ("get_ActiveLayer", _ => Doc.ActiveLayer),
                ("get_Pages", _ => Doc.Pages), ("get_PDFSettings", _ => settings),
                ("Export", Export), ("PublishToPDF", Export)
            });
        }

        private corel.Document Document(string called, string folder, string name, bool dirty,
            (string member, Func<object[], object> answer)[] answers)
        {
            corel.Document made = null;
            var usual = new (string member, Func<object[], object> answer)[]
            {
                ("Close", _ => !dirty && Open.Remove(made)), // with changes it asks in a window, and nobody answers
                ("get_Name", _ => name), ("get_FilePath", _ => folder),
                ("get_FullFileName", _ => folder == "" ? "" : Path.Combine(folder, name)),
                ("get_MasterPage", _ => Master),
                ("get_Dirty", _ => dirty), ("set_Dirty", given => dirty = (bool)given[0]),
                ("Save", _ =>
                {
                    if (Directory.Exists(folder)) File.WriteAllText(Path.Combine(folder, name), Drawing);
                    return dirty = false;
                }),
                ("SaveAs", given =>
                {
                    folder = Path.GetDirectoryName((string)given[0]);
                    name = Path.GetFileName((string)given[0]);
                    File.WriteAllText((string)given[0], Drawing);
                    return dirty = false;
                })
            };
            return made = Make<corel.Document>(called,
                usual.Where(one => answers.All(other => other.member != one.member)).Concat(answers).ToArray());
        }

        public corel.Shape Shape(corel.cdrShapeType type, double x, double y, double width, double height,
            corel.Text text = null, params (string member, Func<object[], object> answer)[] answers)
        {
            return Called("shape" + (Shapes.Count + 1), type, x, y, width, height, text, answers);
        }

        /// <summary>A shape that <see cref="Calls"/> tell of by this name.</summary>
        public corel.Shape Called(string called, corel.cdrShapeType type, double x, double y, double width, double height,
            corel.Text text = null, params (string member, Func<object[], object> answer)[] answers)
        {
            var number = Shapes.Count + 1;
            var shape = Make<corel.Shape>(called, new (string, Func<object[], object>)[]
            {
                ("get_StaticID", _ => number), ("get_Type", _ => type), ("get_LeftX", _ => x), ("get_BottomY", _ => y),
                ("get_RightX", _ => x + width), ("get_TopY", _ => y + height), ("get_CenterX", _ => x + width / 2),
                ("get_CenterY", _ => y + height / 2), ("get_SizeWidth", _ => width), ("get_SizeHeight", _ => height),
                ("get_Text", _ => text), ("get_Layer", _ => Layers[0])
            }.Concat(answers).ToArray());
            Shapes.Add(shape);
            return shape;
        }

        /// <summary>A rectangle with answers of its own.</summary>
        public corel.Shape Rectangle(double x, double y, double width, double height,
            params (string member, Func<object[], object> answer)[] answers)
        {
            return Shape(corel.cdrShapeType.cdrRectangleShape, x, y, width, height, null, answers);
        }

        private corel.Curve Curve()
        {
            Drawn.Clear();
            return Make<corel.Curve>("curve", ("CreateSubPath", from =>
            {
                var path = new List<(double x, double y)> { ((double)from[0], (double)from[1]) };
                Drawn.Add(path);
                return Make<corel.SubPath>("path", ("AppendLineSegment", to => { path.Add(((double)to[0], (double)to[1])); return null; }));
            }));
        }

        private corel.Shape Text(double x, double y, string font)
        {
            var story = Make<corel.TextRange>("story", ("get_Font", _ => font == "" ? UsualFont : font));
            return Shape(corel.cdrShapeType.cdrTextShape, x, y, 60, 10,
                Make<corel.Text>("text", ("get_Story", _ => story)));
        }

        /// <summary>
        /// An object of the interface: what isn't answered is kept from its setter, else empty. "set_*" answers every
        /// setter that has no answer of its own.
        /// </summary>
        public T Make<T>(string name, params (string member, Func<object[], object> answer)[] answers)
        {
            var last = new Dictionary<string, Func<object[], object>>();
            foreach (var one in answers) last[one.member] = one.answer;
            return (T)new Proxy(this, typeof(T), name, last).GetTransparentProxy();
        }

        private sealed class Proxy : RealProxy
        {
            private readonly FakeCorel _of;
            private readonly string _name;
            private readonly Dictionary<string, Func<object[], object>> _answers;
            private readonly Dictionary<string, object> _kept = new Dictionary<string, object>();

            public Proxy(FakeCorel of, Type type, string name, Dictionary<string, Func<object[], object>> answers)
                : base(type)
            {
                _of = of;
                _name = name;
                _answers = answers;
            }

            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                try
                {
                    var value = Answer(call);
                    return new ReturnMessage(value, null, 0, call.LogicalCallContext, call);
                }
                catch (Exception ex)
                {
                    return new ReturnMessage(ex, call);
                }
            }

            private object Answer(IMethodCallMessage call)
            {
                var method = call.MethodName;
                if (method == "GetHashCode") return _name.GetHashCode();
                if (method == "Equals") return ReferenceEquals(call.Args[0], GetTransparentProxy());
                if (method == "ToString") return _name;
                if (method == "GetType") return GetProxiedType();
                var getter = method.StartsWith("get_", StringComparison.Ordinal);
                if (!getter && method != "GetEnumerator")
                    lock (_of.Calls)
                        _of.Calls.Add(_name + "." + method + "(" +
                                      string.Join(", ", call.Args.Select(one => Convert.ToString(one, CultureInfo.InvariantCulture))) + ")");
                if (method.StartsWith("set_", StringComparison.Ordinal))
                    _kept["get_" + method.Substring(4)] = call.Args[call.ArgCount - 1];
                Func<object[], object> answer;
                if (_of.Answers.TryGetValue(_name + "." + method, out answer) || _answers.TryGetValue(method, out answer))
                    return answer(call.Args);
                if (method.StartsWith("set_", StringComparison.Ordinal) && _answers.TryGetValue("set_*", out answer))
                    return answer(call.Args);
                object kept;
                if (_kept.TryGetValue(method, out kept)) return kept;
                var type = ((System.Reflection.MethodInfo)call.MethodBase).ReturnType;
                if (type == typeof(IEnumerator)) return new object[0].GetEnumerator();
                if (_of.IsDeep && type.IsInterface)
                    return _kept[method] = new Proxy(_of, type, _name + "." + (getter ? method.Substring(4) : method + "()"),
                        new Dictionary<string, Func<object[], object>>()).GetTransparentProxy();
                return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
            }
        }
    }
}
