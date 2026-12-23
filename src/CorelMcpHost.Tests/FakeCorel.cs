using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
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

        /// <summary>The documents open in it.</summary>
        public readonly List<corel.Document> Open = new List<corel.Document>();

        /// <summary>What a path opens as, and what a new document is.</summary>
        public Func<string, corel.Document> Opens;
        public Func<corel.Document> Creates;

        /// <summary>The font a text gets when none is named.</summary>
        public string UsualFont = "Arial";

        public readonly corel.Application App;
        public readonly corel.Document Doc;

        public FakeCorel(bool open = true)
        {
            var shapes = Make<corel.Shapes>("shapes",
                ("get_Count", _ => Shapes.Count),
                ("get_Item", given => Shapes[Convert.ToInt32(given[0]) - 1]),
                ("GetEnumerator", _ => ((IEnumerable)Shapes).GetEnumerator()));
            var layer = Make<corel.Layer>("layer",
                ("get_Name", _ => "Layer 1"),
                ("get_Shapes", _ => shapes),
                ("CreateRectangle2", given => Shape(corel.cdrShapeType.cdrRectangleShape,
                    (double)given[0], (double)given[1], (double)given[2], (double)given[3])),
                ("CreateArtisticText", given => Text((double)given[0], (double)given[1], (string)given[5])));
            var area = Make<corel.Rect>("page area", ("get_Width", _ => 210.0), ("get_Height", _ => 297.0));
            var page = Make<corel.Page>("page",
                ("get_Name", _ => "Page 1"), ("get_Index", _ => 1), ("get_SizeWidth", _ => 210.0),
                ("get_SizeHeight", _ => 297.0), ("get_Shapes", _ => shapes), ("get_ActiveLayer", _ => layer),
                ("get_BoundingBox", _ => area));
            var pages = Make<corel.Pages>("pages", ("get_Count", _ => 1), ("get_Item", _ => page));
            Doc = Document("doc", "", "Untitled-1",
                ("get_ActivePage", _ => page), ("get_ActiveLayer", _ => layer), ("get_Pages", _ => pages));
            if (open) Open.Add(Doc);
            var documents = Make<corel.Documents>("documents",
                ("get_Count", _ => Open.Count), ("get_Item", given => Open[Convert.ToInt32(given[0]) - 1]));
            App = Make<corel.Application>("app",
                ("get_ActiveDocument", _ => Open.FirstOrDefault()), ("get_Documents", _ => documents),
                ("get_ActiveShape", _ => Shapes.LastOrDefault()),
                ("OpenDocument", given => First(Opens((string)given[0]))),
                ("CreateDocument", _ => First(Creates())),
                ("CreateStructExportOptions", _ => Make<corel.StructExportOptions>("options")));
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

        private corel.Document Document(string called, string folder, string name, bool dirty,
            (string member, Func<object[], object> answer)[] answers)
        {
            corel.Document made = null;
            var usual = new (string member, Func<object[], object> answer)[]
            {
                ("Close", _ => !dirty && Open.Remove(made)), // with changes it asks in a window, and nobody answers
                ("get_Name", _ => name), ("get_FilePath", _ => folder),
                ("get_FullFileName", _ => folder == "" ? "" : Path.Combine(folder, name)),
                ("get_Dirty", _ => dirty), ("set_Dirty", given => dirty = (bool)given[0]),
                ("Save", _ => dirty = false),
                ("SaveAs", given =>
                {
                    folder = Path.GetDirectoryName((string)given[0]);
                    name = Path.GetFileName((string)given[0]);
                    File.WriteAllText((string)given[0], "a drawing");
                    return dirty = false;
                })
            };
            return made = Make<corel.Document>(called,
                usual.Where(one => answers.All(other => other.member != one.member)).Concat(answers).ToArray());
        }

        public corel.Shape Shape(corel.cdrShapeType type, double x, double y, double width, double height,
            corel.Text text = null)
        {
            var number = Shapes.Count + 1;
            var shape = Make<corel.Shape>("shape" + number,
                ("get_StaticID", _ => number), ("get_Type", _ => type), ("get_LeftX", _ => x), ("get_BottomY", _ => y),
                ("get_SizeWidth", _ => width), ("get_SizeHeight", _ => height), ("get_Name", null),
                ("get_Text", _ => text));
            Shapes.Add(shape);
            return shape;
        }

        private corel.Shape Text(double x, double y, string font)
        {
            var story = Make<corel.TextRange>("story", ("get_Font", _ => font == "" ? UsualFont : font));
            return Shape(corel.cdrShapeType.cdrTextShape, x, y, 60, 10,
                Make<corel.Text>("text", ("get_Story", _ => story)));
        }

        /// <summary>An object of the interface: what isn't answered is kept from its setter, else empty.</summary>
        public T Make<T>(string name, params (string member, Func<object[], object> answer)[] answers)
        {
            return (T)new Proxy(typeof(T), name, Calls,
                answers.Where(one => one.answer != null).ToDictionary(one => one.member, one => one.answer))
                .GetTransparentProxy();
        }

        private sealed class Proxy : RealProxy
        {
            private readonly string _name;
            private readonly List<string> _calls;
            private readonly Dictionary<string, Func<object[], object>> _answers;
            private readonly Dictionary<string, object> _kept = new Dictionary<string, object>();

            public Proxy(Type type, string name, List<string> calls, Dictionary<string, Func<object[], object>> answers)
                : base(type)
            {
                _name = name;
                _calls = calls;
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
                    lock (_calls) _calls.Add(_name + "." + method + "(" + string.Join(", ", call.Args) + ")");
                if (method.StartsWith("set_", StringComparison.Ordinal))
                    _kept["get_" + method.Substring(4)] = call.Args[call.ArgCount - 1];
                Func<object[], object> answer;
                if (_answers.TryGetValue(method, out answer)) return answer(call.Args);
                object kept;
                if (_kept.TryGetValue(method, out kept)) return kept;
                var type = ((System.Reflection.MethodInfo)call.MethodBase).ReturnType;
                return type.IsValueType && type != typeof(void) ? Activator.CreateInstance(type) : null;
            }
        }
    }
}
