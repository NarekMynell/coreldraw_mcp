using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Host;
using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    [Collection("corel thread")]
    public class ScriptTests
    {
        private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

        private readonly FakeCorel _fake = new FakeCorel();
        private readonly CorelThread _thread;

        public ScriptTests(CorelThread thread)
        {
            _thread = thread;
            thread.Use(_fake);
        }

        private static JsonValue Run(string code)
        {
            return ScriptRunner.Run(code, Limit);
        }

        private static string Refused(string code)
        {
            return Assert.Throws<ToolArgumentException>(() => Run(code)).Message;
        }

        [Fact]
        public void An_expression_gives_its_value()
        {
            Assert.Equal(3, Run("1 + 2")["result"].Value<int>());
            Assert.Equal("Page 1", Run("page.Name")["result"].AsString());
        }

        [Fact]
        public void A_call_without_a_value_runs_as_a_statement()
        {
            Assert.Equal(JsonType.Null, Run("doc.ClearSelection()")["result"].Type);
            Assert.Contains("doc.ClearSelection()", _fake.Calls);
        }

        [Fact]
        public void Statements_make_shapes_and_return_them()
        {
            var made = Run("var r = layer.CreateRectangle2(10, 20, 30, 40);\nr.Name = \"plate\";\nreturn r;")["result"];
            Assert.Equal("rectangle", made["type"].AsString());
            Assert.Equal("plate", made["name"].AsString());
            Assert.Equal(20, made["y"].Value<double>());
            Assert.Equal(40, made["height"].Value<double>());
        }

        [Fact]
        public void Constants_go_by_their_bare_names_and_collections_by_their_type()
        {
            _fake.Shape(corel.cdrShapeType.cdrRectangleShape, 0, 0, 1, 1);
            _fake.Shape(corel.cdrShapeType.cdrTextShape, 0, 0, 1, 1);
            var code = "var n = 0; foreach (Shape s in layer.Shapes) if (s.Type == cdrTextShape) n++;\n" +
                       "return new { n, all = layer.Shapes.Cast<Shape>().Count() };";
            var result = Run(code)["result"];
            Assert.Equal(1, result["n"].Value<int>());
            Assert.Equal(2, result["all"].Value<int>());
        }

        [Fact]
        public void A_name_of_the_scope_may_be_declared_again()
        {
            Assert.Equal("Untitled-1", Run("var doc = app.ActiveDocument; return doc.Name;")["result"].AsString());
        }

        [Fact]
        public void Functions_types_and_usings_have_their_place()
        {
            var code = "using System.Diagnostics;\nint Twice(int x) => 2 * x;\n" +
                       "return new P { A = Twice(3) };\nclass P { public int A; }";
            Assert.Equal(6, Run(code)["result"]["A"].Value<int>());
        }

        [Fact]
        public void A_last_semicolon_left_out_is_put_in()
        {
            Assert.Equal(5, Run("var x = 5;\nreturn x")["result"].Value<int>());
        }

        [Fact]
        public void Errors_name_their_line_and_what_was_meant()
        {
            var said = Refused("var r = layer.CreateRectangle2(0, 0, 1, 1);\n  layer.CreateRectangl2(0, 0, 1, 1);");
            Assert.Contains("nothing ran", said);
            Assert.Contains("line 2, column 9: 'Layer' does not contain a definition for 'CreateRectangl2'", said);
            Assert.Contains("CreateRectangle2", said.Substring(said.IndexOf("near", StringComparison.Ordinal)));
            Assert.Empty(_fake.Shapes);
        }

        [Theory]
        [InlineData("var r = new ShapeRange();\nr.Add(layer.CreateRectangle2(0, 0, 1, 1));\nreturn r.Count;", 1)]
        [InlineData("ShapeRange r = null; if (r == null) r = new ShapeRange { }; return r.Count;", 0)]
        [InlineData("return new[] { 1, 2 }.Select(n => new ShapeRange().Count + n).Sum();", 3)]
        public void What_a_macro_makes_with_new_the_application_makes(string code, int result)
        {
            Assert.Equal(result, Run(code)["result"].Value<int>());
            Assert.Contains("app.CreateShapeRange()", _fake.Calls);
        }

        [Fact]
        public void What_it_is_given_as_it_is_made_it_gets()
        {
            Assert.Equal("5 True", Run("var width = 5;\nvar box = new StructExportOptions {\n  SizeX = width,\n  MaintainAspect = true\n};\n" +
                                       "return box.SizeX + \" \" + box.MaintainAspect;")["result"].AsString());
        }

        [Theory]
        [InlineData("var r = new Rect { X = 3 }; return r.X; class Rect { public int X; }")]
        [InlineData("return Of(3); int Of(int x) => new Color { X = x }.X; struct Color { public int X; }")]
        [InlineData("using Curve = System.Collections.Generic.List<int>; var all = new Curve { 1, 2, 3 }; return all.Count;")]
        [InlineData("return new List<int> { 1, 2, 3 }.Count;")]
        public void What_isnt_CorelDRAWs_is_made_as_it_was_written(string code)
        {
            Assert.Equal(3, Run(code)["result"].Value<int>());
        }

        [Fact]
        public void What_nobody_can_make_from_outside_is_told_so()
        {
            var said = Refused("page.Name.ToString();\n" +
                               "throw new System.Runtime.InteropServices.COMException(\"no class\", unchecked((int)0x80040154));");
            Assert.StartsWith("line 2: COMException: no class (0x80040154)\nCorelDRAW's objects aren't made with 'new' from outside it", said);
        }

        [Fact]
        public void A_call_with_wrong_arguments_gets_the_signature()
        {
            Assert.Contains("CreateEllipse2(double CenterX, double CenterY, double Radius1", Refused("layer.CreateEllipse2(1)"));
        }

        [Fact]
        public void A_constant_with_a_slip_gets_its_name()
        {
            Assert.Contains("near: cdrPDF", Refused("return cdrPDFF;"));
            Assert.Contains("go as numbers, this one is 3", Refused("dynamic f = null; f.Units = dxfMillimeters;"));
        }

        [Theory]
        // one name, a type's, a named argument's, one of a call that may be of nothing, one of a type's own
        [InlineData("return page.name;", "Name for name")]
        [InlineData("shape one = layer.CreateRectangle2(0, 0, 1, 1); return page.Name;", "Shape for shape")]
        [InlineData("layer.CreateRectangle2(X: 0, Y: 0, width: 1, Height: 1); return page.Name;", "x for X, y for Y, Width for width")]
        [InlineData("return page?.name;", "Name for name")]
        [InlineData("var all = new list<int> { 1 }; return page.Name;", "List for list")]
        [InlineData("return layer.Shapes.cast<Shape>().Count() == 0 ? page.Name : null;", "Cast for cast")]
        [InlineData("return cdrpdf == cdrPDF ? page.Name : null;", "cdrPDF for cdrpdf")]
        // each is known only once the one before is right, and each is told once
        [InlineData("return Doc.activepage.NAME;", "doc for Doc, ActivePage for activepage, Name for NAME")]
        [InlineData("page.name.ToString();\nreturn page.name;", "Name for name")]
        public void A_name_in_other_letters_is_put_right_and_told(string code, string told)
        {
            Assert.Equal("Page 1", Run(code)["result"].AsString());
            Assert.Equal("C# tells capital letters from small ones, and these were put right: " + told + ".", Assert.Single(Notes.Take()));
        }

        [Fact]
        public void What_only_looks_like_a_name_stays_as_it_was_written()
        {
            Assert.Equal("page.name", Run("/* page.name */ return \"page.name\";")["result"].AsString());
            Assert.Empty(Notes.Take());
            Assert.Equal("page.name Page 1", Run("return \"page.name \" + page.name;")["result"].AsString());
            Notes.Take();
        }

        [Theory]
        [InlineData("var ab = 1; var aB = 2; return AB;", "'AB' does not exist")] // either could be meant
        [InlineData("return shape;", "'shape' does not exist")] // a type is no value
        [InlineData("return page.name.Lenght;", "line 1, column 18")] // the rest is still wrong, and stands where it stood
        public void Where_that_does_not_mend_it_nothing_runs(string code, string said)
        {
            Assert.Contains(said, Refused(code));
            Notes.Take();
        }

        [Fact]
        public void A_name_one_step_further_is_told()
        {
            Assert.Contains("(it has Curve.SubPaths", Refused("Shape one = null; return one.SubPaths.Count;"));
            Assert.DoesNotContain("it has", Refused("Shape one = null; return one.Subpathes;"));
        }

        [Fact]
        public void One_run_is_one_undo_step_with_the_screen_still()
        {
            Run("layer.CreateRectangle2(0, 0, 1, 1)");
            Assert.Equal(new[]
            {
                "app.set_Optimization(True)", "doc.BeginCommandGroup(Claude)"
            }, _fake.Calls.Where(call => !call.Contains("Unit")).Take(2));
            Assert.Equal(new[] { "doc.EndCommandGroup()", "app.set_Optimization(False)", "app.Refresh()" },
                _fake.Calls.Skip(_fake.Calls.Count - 3));
        }

        [Fact]
        public void Other_sessions_can_tell_that_code_or_a_batch_is_under_way()
        {
            var before = HostContext.Connection;
            HostContext.Connection = new CorelConnection(new HostSettings());
            HostContext.Connection.Hold(_fake.App, Process.GetCurrentProcess(), false); // a process like no other test's
            try
            {
                var pid = HostContext.Connection.Pid;
                var seen = new List<bool>();
                _fake.Open.Clear();
                _fake.Open.Add(_fake.Document("doc", "", "Untitled-1",
                    ("get_Title", _ => { seen.Add(AtWork.Anyone(pid)); return "plate"; })));
                Assert.Equal("plate", Run("doc.Title")["result"].AsString());

                var registry = new ToolRegistry();
                BatchTools.Register(registry);
                registry.Define("look", "Looks who is at work.", null, args =>
                {
                    seen.Add(AtWork.Anyone(pid));
                    return JsonValue.Null;
                });
                AtWork.Follow(registry);
                Assert.True(registry.TryGet("batch", out var batch));
                batch.Handler(new JsonObject
                    { ["operations"] = new JsonArray { new JsonObject { ["tool"] = "look" } } });

                Assert.Equal(new[] { true, true }, seen);
                Assert.False(AtWork.Anyone(pid));
            }
            finally
            {
                HostContext.Connection = before;
            }
        }

        [Fact]
        public void A_failure_names_its_line_and_leaves_CorelDRAW_as_it_was()
        {
            var said = Refused("print(\"begun\");\nstring s = null;\nreturn s.Length;");
            Assert.StartsWith("line 3: NullReferenceException", said);
            Assert.Contains("begun", said);
            Assert.Equal("app.Refresh()", _fake.Calls.Last());
            Assert.Contains("doc.EndCommandGroup()", _fake.Calls);
        }

        [Fact]
        public void Lines_hold_in_loops_functions_and_branches()
        {
            Assert.StartsWith("line 4: DivideByZeroException", Refused(
                "int Half(int x)\n{\n    var none = 0;\n    return x / none;\n}\nforeach (var n in new[] { 1, 2 })\n    Half(n);"));
            Assert.StartsWith("line 3: FormatException", Refused(
                "for (var i = 0; i < 3; i++)\n  if (i < 2) print(i);\n  else int.Parse(\"x\");"));
            Assert.Equal(6, Run("var n = 0; foreach (var (a, b) in new[] { (1, 2), (1, 2) }) n += a + b; return n;")
                ["result"].Value<int>());
        }

        [Fact]
        public void Without_a_document_it_says_so()
        {
            _thread.Use(new FakeCorel(false));
            Assert.Contains("No document is open", Refused("return page.Name;"));
            Assert.Equal(1, Run("return 1;")["result"].Value<int>());
        }

        [Fact]
        public void Numbers_are_in_millimetres_whatever_the_document_was_in()
        {
            Assert.NotEqual(corel.cdrUnit.cdrMillimeter, _fake.Doc.Unit);
            Run("var d = doc; return 0;");
            Assert.Equal(corel.cdrUnit.cdrMillimeter, _fake.Doc.Unit);
        }

        [Theory]
        [InlineData("while (true) { }")]
        [InlineData("var n = 0; while (true) { try { n++; } catch (Exception) { } }")]
        [InlineData("while (true);")]
        [InlineData("do { } while (true);")]
        [InlineData("for (;;) page.Shapes.All();")]
        [InlineData("Enumerable.Repeat(0, int.MaxValue).Sum(n => Enumerable.Range(0, 1000).Count(m => m % 2 == n))")]
        [InlineData("System.Threading.Thread.Sleep(-1);")]
        public void Code_that_never_ends_is_stopped_at_its_limit(string code)
        {
            var watch = Stopwatch.StartNew();
            var said = Assert.Throws<ToolArgumentException>(
                () => ScriptRunner.Run(code, TimeSpan.FromSeconds(1))).Message;
            Assert.Contains("ran longer than 1 s", said);
            Assert.InRange(watch.Elapsed.TotalSeconds, 0.9, 15); // a busy PC takes a while to compile it
            Assert.Equal(2, Run("1 + 1")["result"].Value<int>()); // the thread lives on
        }

        [Fact]
        public void Code_is_stopped_when_the_client_takes_the_call_back()
        {
            var watch = Stopwatch.StartNew();
            new Timer(_ => ScriptRunner.Cancel(), null, 500, Timeout.Infinite);
            Assert.Contains("taken back", Refused("while (true) System.Threading.Thread.Sleep(10);"));
            Assert.InRange(watch.Elapsed.TotalSeconds, 0.4, 15);
        }

        [Fact]
        public void As_the_server_ends_code_is_stopped_before_its_client_ends_it()
        {
            Assert.Equal(1, Run("1")["result"].Value<int>()); // the compiler is warm
            var ended = new ManualResetEventSlim();
            string said = null;
            new Thread(() =>
            {
                said = Refused("app.Visible = true; System.Threading.Thread.Sleep(20000);");
                ended.Set();
            }) { IsBackground = true }.Start();
            Assert.True(SpinWait.SpinUntil(() => _fake.App.Visible, 10000)); // it has begun
            var watch = Stopwatch.StartNew();
            ScriptRunner.Cancel(); // it was just taken back
            ScriptRunner.Cancel(atTheEnd: true);
            Assert.True(ended.Wait(10000));
            Assert.InRange(watch.ElapsedMilliseconds, 0, 450); // Claude Code leaves it 500
            Assert.Contains("taken back", said);
            Assert.Equal("app.Refresh()", _fake.Calls.Last());
        }

        [Fact]
        public void What_is_no_longer_there_is_a_mistake_of_the_code_while_CorelDRAW_is()
        {
            var before = HostContext.Connection;
            HostContext.Connection = new CorelConnection(new HostSettings());
            try
            {
                HostContext.Connection.Hold(_fake.App, null, true);
                Assert.StartsWith("line 2: COMException", Refused(
                    "print(1);\nthrow new System.Runtime.InteropServices.COMException(\"closed\", unchecked((int)0x80010108));"));
            }
            finally
            {
                HostContext.Connection = before;
            }
        }

        [Fact]
        public void A_CorelDRAW_that_is_gone_is_told_by_the_connection_not_here()
        {
            _thread.Around = work => work();
            var gone = Assert.Throws<COMException>(
                () => Run("throw new System.Runtime.InteropServices.COMException(\"gone\", unchecked((int)0x800706BA));"));
            Assert.True(CorelConnection.IsGone(gone));
        }

        [Fact]
        public void Values_come_as_a_model_reads_them()
        {
            var result = Run(
                "return new Dictionary<string, object> { [\"n\"] = 1.0 / 3, [\"when\"] = new DateTime(2026, 12, 23), " +
                "[\"kind\"] = cdrTextShape, [\"none\"] = null, [\"pair\"] = (1, \"b\"), [\"many\"] = Enumerable.Range(0, 250) };"
                )["result"];
            Assert.Equal(0.333333, result["n"].Value<double>());
            Assert.Equal("2026-12-23T00:00:00", result["when"].AsString());
            Assert.Equal("cdrTextShape", result["kind"].AsString());
            Assert.Equal(JsonType.Null, result["none"].Type);
            Assert.Equal("b", result["pair"]["Item2"].AsString());
            Assert.Equal(201, result["many"].Count);
            Assert.Equal("(50 more)", result["many"][200].AsString());
        }

        [Fact]
        public void Prints_are_kept_up_to_a_point()
        {
            var printed = Run("for (var i = 0; i < 3000; i++) print(\"line \" + i); print(new { a = 1 });")["printed"].AsString();
            Assert.StartsWith("line 0\nline 1\n", printed);
            Assert.InRange(printed.Length, 15000, 21000);
            Assert.Contains("more prints left out", printed);
        }
    }
}
