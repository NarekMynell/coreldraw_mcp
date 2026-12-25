using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>
    /// How a file has numbers made of others: the colours of a gradient of how far along it they are.
    /// </summary>
    internal abstract class PdfFunction
    {
        /// <summary>One may be made of others so many times over; and none takes more numbers than that.</summary>
        private const int Deepest = 8, MostTaken = 4;

        /// <summary>Between what the numbers lie that it takes, and those that it makes; null: anything.</summary>
        private double[] _domain, _range;

        /// <summary>How many numbers it makes.</summary>
        public int Makes { get; protected set; }

        /// <param name="file">Where it is.</param>
        /// <param name="said">One, or a list of them, each of which makes some of the numbers.</param>
        /// <param name="takes">How many numbers it is given.</param>
        /// <param name="known">Those of the file that were read before.</param>
        /// <returns>null: it is none, or it isn't told here what it makes.</returns>
        public static PdfFunction Of(PdfFile file, object said, int takes, Dictionary<object, PdfFunction> known, int depth = 0)
        {
            said = file.Get(said);
            if (said == null || depth > Deepest || takes > MostTaken) return null;
            if (known.TryGetValue(said, out var made)) return made;
            known[said] = null; // one that is made of itself is none
            if (said is List<object> list)
            {
                var each = list.Take(MostTaken * MostTaken * 2).Select(one => Of(file, one, takes, known, depth + 1)).ToArray();
                return each.Length == 0 || each.Contains(null) ? null
                    : known[said] = new Beside { Each = each, Makes = each.Sum(one => one.Makes) };
            }
            var dict = PdfFile.Dict(said);
            var domain = file.Numbers(dict?["Domain"], 2 * takes);
            if (domain == null) return null;
            switch ((int)file.Number(dict, "FunctionType", -1))
            {
                case 0:
                    made = Table.Of(file, said as PdfStream, takes);
                    break;
                case 2:
                    double[] from = file.Numbers(dict["C0"], 1) ?? new double[] { 0 }, to = file.Numbers(dict["C1"], 1) ?? new double[] { 1 };
                    if (takes == 1 && from.Length == to.Length)
                        made = new Rising { From = from, To = to, Power = file.Number(dict, "N", 1), Makes = from.Length };
                    break;
                case 3:
                    var parts = (file.Get(dict, "Functions") as List<object>)?.Select(one => Of(file, one, 1, known, depth + 1)).ToArray();
                    if (takes != 1 || parts == null || parts.Length == 0 || parts.Contains(null)) break;
                    double[] ends = file.Numbers(dict["Bounds"], parts.Length - 1), encode = file.Numbers(dict["Encode"], 2 * parts.Length);
                    if (ends != null && encode != null) made = new After { Each = parts, Ends = ends, Encode = encode, Makes = parts.Min(one => one.Makes) };
                    break;
                case 4:
                    made = PdfProgram.Of(file, said as PdfStream, domain);
                    break;
            }
            if (made == null) return null;
            made._domain = domain;
            made._range = file.Numbers(dict["Range"], 2 * made.Makes);
            return known[said] = made;
        }

        /// <summary>What it makes of those.</summary>
        public double[] At(params double[] of)
        {
            var made = Made(Held(of, _domain));
            return _range == null ? made : Held(made, _range);
        }

        protected abstract double[] Made(double[] of);

        private static double[] Held(double[] numbers, double[] between)
        {
            return between == null ? numbers
                : numbers.Select((one, i) => 2 * i + 1 < between.Length ? Math.Max(between[2 * i], Math.Min(between[2 * i + 1], one)) : one).ToArray();
        }

        /// <summary>What lies between two others as a number does between its two.</summary>
        private static double Between(double one, double low, double high, double from, double to)
        {
            return high == low ? from : from + (one - low) * (to - from) / (high - low);
        }

        /// <summary>Several, each of which makes some of the numbers.</summary>
        private sealed class Beside : PdfFunction
        {
            public PdfFunction[] Each;

            protected override double[] Made(double[] of)
            {
                return Each.SelectMany(one => one.At(of)).ToArray();
            }
        }

        /// <summary>From one colour to another, evenly or in a bend.</summary>
        private sealed class Rising : PdfFunction
        {
            public double[] From, To;
            public double Power;

            protected override double[] Made(double[] of)
            {
                var far = Math.Pow(of[0], Power);
                return From.Select((one, i) => one + far * (To[i] - one)).ToArray();
            }
        }

        /// <summary>One after another.</summary>
        private sealed class After : PdfFunction
        {
            public PdfFunction[] Each;
            public double[] Ends, Encode;

            protected override double[] Made(double[] of)
            {
                var which = 0;
                while (which < Each.Length - 1 && of[0] >= Ends[which]) which++;
                double low = which == 0 ? _domain[0] : Ends[which - 1], high = which == Each.Length - 1 ? _domain[1] : Ends[which];
                return Each[which].At(Between(of[0], low, high, Encode[2 * which], Encode[2 * which + 1])).Take(Makes).ToArray();
            }
        }

        /// <summary>Numbers in a table with so many steps for each that it takes; between two of them it goes evenly.</summary>
        private sealed class Table : PdfFunction
        {
            private byte[] _data;
            private int _bits;
            private int[] _steps;
            private double[] _encode, _decode;

            public static Table Of(PdfFile file, PdfStream stream, int takes)
            {
                var steps = file.Numbers(stream?.Dict["Size"], takes)?.Take(takes).Select(one => (int)Math.Max(1, Math.Min(1 << 16, one))).ToArray();
                var range = file.Numbers(stream?.Dict["Range"], 2);
                var bits = (int)file.Number(stream?.Dict, "BitsPerSample", 0);
                if (steps == null || range == null || bits < 1 || bits > 32 || !(file.Read(stream) is byte[] data)) return null;
                var makes = range.Length / 2;
                return new Table
                {
                    Makes = makes, _data = data, _bits = bits, _steps = steps, _decode = file.Numbers(stream.Dict["Decode"], 2 * makes) ?? range,
                    _encode = file.Numbers(stream.Dict["Encode"], 2 * takes) ?? steps.SelectMany(one => new[] { 0.0, one - 1 }).ToArray()
                };
            }

            protected override double[] Made(double[] of)
            {
                var low = new int[of.Length];
                var past = new double[of.Length];
                for (var i = 0; i < of.Length; i++)
                {
                    var at = Between(of[i], _domain[2 * i], _domain[2 * i + 1], _encode[2 * i], _encode[2 * i + 1]);
                    at = at > 0 ? Math.Min(_steps[i] - 1, at) : 0; // not when it is no number either
                    low[i] = Math.Min((int)at, Math.Max(0, _steps[i] - 2));
                    past[i] = at - low[i];
                }
                // Of all that stand round it, each by how near it is.
                var made = new double[Makes];
                for (var corner = 0; corner < 1 << of.Length; corner++)
                {
                    double much = 1;
                    long place = 0, step = 1;
                    for (var i = 0; i < of.Length; i++)
                    {
                        var next = corner >> i & 1;
                        much *= next == 1 ? past[i] : 1 - past[i];
                        place += (low[i] + next) * step;
                        step *= _steps[i];
                    }
                    if (much > 0)
                        for (var i = 0; i < Makes; i++) made[i] += much * One(place * Makes + i);
                }
                return made.Select((one, i) => Between(one, 0, 1, _decode[2 * i], _decode[2 * i + 1])).ToArray();
            }

            /// <summary>A number of the table, 0 to 1; what it lacks is a nought.</summary>
            private double One(long which)
            {
                double said = 0;
                var bit = which * _bits;
                for (var left = _bits; left > 0;)
                {
                    int from = (int)(bit & 7), some = Math.Min(left, 8 - from);
                    var here = bit >> 3 < _data.Length ? _data[bit >> 3] : 0;
                    said = said * (1 << some) + (here >> (8 - from - some) & ((1 << some) - 1));
                    bit += some;
                    left -= some;
                }
                return said / (Math.Pow(2, _bits) - 1);
            }
        }
    }
}
