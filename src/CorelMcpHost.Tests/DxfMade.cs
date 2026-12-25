using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using CorelMcp.Host;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>Drawings for a cutting table made in a few words, and what the check says of them.</summary>
    public abstract class DxfTests : IDisposable
    {
        protected readonly string _path = Path.Combine(Path.GetTempPath(), "CorelMcpTests-" + Guid.NewGuid().ToString("N") + ".dxf");

        public void Dispose()
        {
            File.Delete(_path);
        }

        protected JsonObject Checked(string entities, double thickness = 0, int? units = 4, string blocks = "", string unit = "mm",
            string[] cut = null, (double, double)? drawn = null, (double, double)? size = null, int? pieces = null,
            int? holes = null, string year = "AC1015", string tables = "")
        {
            Write(entities, units, blocks, year, tables);
            return DxfCheck.Of(_path, new DxfPlan
            {
                Unit = unit, Thickness = thickness, Cut = cut, Drawn = drawn, Size = size, Pieces = pieces, Holes = holes
            });
        }

        protected void Write(string entities, int? units = 4, string blocks = "", string year = "AC1015", string tables = "")
        {
            File.WriteAllText(_path, "0\nSECTION\n2\nHEADER\n9\n$ACADVER\n1\n" + year + "\n" +
                                     (units == null ? "" : "9\n$INSUNITS\n70\n" + units + "\n") +
                                     "0\nENDSEC\n0\nSECTION\n2\nTABLES\n0\nTABLE\n2\nLAYER\n70\n9\n" + tables +
                                     "0\nENDTAB\n0\nENDSEC\n0\nSECTION\n2\nBLOCKS\n" + blocks + "0\nENDSEC\n" +
                                     "0\nSECTION\n2\nENTITIES\n" + entities + "0\nENDSEC\n0\nEOF\n");
        }

        protected static string Entity(string kind, string layer, params (int code, object value)[] pairs)
        {
            return string.Concat(new (int code, object value)[] { (0, kind), (8, layer) }.Concat(pairs)
                .Select(one => string.Format(CultureInfo.InvariantCulture, "{0}\n{1}\n", one.code, one.value)));
        }

        /// <summary>A layer's own entry: off by a colour below nothing, frozen by the first of its flags.</summary>
        protected static string Layer(string name, int flags = 0, int colour = 7)
        {
            return "0\nLAYER\n2\n" + name + "\n70\n" + flags + "\n62\n" + colour + "\n";
        }

        protected static string Line(double x1, double y1, double x2, double y2, string layer = "0")
        {
            return Entity("LINE", layer, (10, x1), (20, y1), (11, x2), (21, y2));
        }

        protected static string Circle(double x, double y, double r, string layer = "0")
        {
            return Entity("CIRCLE", layer, (10, x), (20, y), (40, r));
        }

        /// <summary>A closed polyline of corners: x, y and the bulge of the side that follows.</summary>
        protected static string Outline(IEnumerable<(double x, double y, double bulge)> corners, string layer = "0")
        {
            var all = corners.ToList();
            return Entity("LWPOLYLINE", layer, new (int, object)[] { (90, all.Count), (70, 1) }.Concat(
                all.SelectMany(one => new (int, object)[] { (10, one.x), (20, one.y), (42, one.bulge) })).ToArray());
        }

        /// <summary>The corners turned round the origin and moved.</summary>
        protected static IEnumerable<(double x, double y, double bulge)> Turned(
            IEnumerable<(double x, double y, double bulge)> corners, double degrees, double x = 0, double y = 0)
        {
            double cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
            return corners.Select(one => (one.x * cos - one.y * sin + x, one.x * sin + one.y * cos + y, one.bulge));
        }

        protected static string Rectangle(double x, double y, double width, double height, string layer = "0")
        {
            return Outline(new[] { (x, y, 0.0), (x + width, y, 0), (x + width, y + height, 0), (x, y + height, 0) }, layer);
        }

        protected static double Number(JsonValue value)
        {
            return value.Value<double>();
        }

        protected static double[] Numbers(JsonObject said, params string[] names)
        {
            return names.Select(name => Number(said[name])).ToArray();
        }

        /// <summary>So wide, so high and so many metres of cut, but for what flattening its curves takes away.</summary>
        protected static void Near(JsonObject said, double width, double height, double metres)
        {
            var found = Numbers(said, "widthMm", "heightMm", "cutMetres");
            Assert.InRange(found[0], width - 0.025, width + 0.025);
            Assert.InRange(found[1], height - 0.025, height + 0.025);
            Assert.InRange(found[2], metres - 0.0051, metres + 0.0051);
        }

        protected static List<string> Texts(JsonObject said, string name)
        {
            return ((JsonArray)said[name]).Select(one => one.AsString()).ToList();
        }

        protected static string Only(JsonObject said, string name)
        {
            return Assert.Single(Texts(said, name));
        }
    }
}
