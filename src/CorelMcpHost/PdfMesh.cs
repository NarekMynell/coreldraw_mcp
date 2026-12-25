using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>A mesh of small gradients, triangles or patches with bent sides: where these lie, and in what colours.</summary>
    internal sealed class PdfMesh
    {
        /// <summary>
        /// One patch is looked at as so many rows of so many squares, one of many as fewer; and all of a mesh is parted in so many at
        /// most, both ways. What comes near more of these than so many isn't noted at each.
        /// </summary>
        private const int Rows = 8, Fewest = 2, Cells = 256, Wide = 64;

        private readonly Looking _looking;

        /// <summary>
        /// Which pieces come near each of the squares the mesh is parted in, and those that come near many; where each lies, and all.
        /// </summary>
        private List<int>[] _near;
        private readonly List<int> _wide = new List<int>();
        private Box[] _boxes;
        private Box _box;
        private int _cells, _rows;

        /// <summary>One after another, as they are laid. What the file has no data for isn't there.</summary>
        public readonly List<PdfPiece> Pieces = new List<PdfPiece>();

        /// <param name="kind">4 triangles one after another, 5 rows of corners, 6 patches, 7 patches with handles inside them.</param>
        /// <param name="ink">What the colours are written in; null: a corner has one number, of which a function makes them.</param>
        public PdfMesh(PdfFile file, PdfStream stream, int kind, PdfInk ink, Looking looking)
        {
            _looking = looking;
            var dict = stream?.Dict;
            int place = Bits("BitsPerCoordinate"), light = Bits("BitsPerComponent"), flag = kind == 5 ? 0 : Bits("BitsPerFlag");
            var parts = ink == null || ink.Table != null ? 1 : ink.Parts;
            var decode = file.Numbers(dict?["Decode"], 4);
            if (decode == null || place == 0 || !(file.Read(stream) is byte[] data)) return;
            long at = 0, all = 8L * data.Length;

            if (kind == 4)
                for (Corner[] last = null; Next(out var turn) is Corner corner;)
                {
                    var next = turn != 0 && last != null ? new[] { last[turn == 1 ? 1 : 0], last[2], corner }
                        : Next(out _) is Corner second && Next(out _) is Corner third ? new[] { corner, second, third } : null;
                    if (next == null) break;
                    Put(last = next);
                }
            else if (kind == 5)
            {
                var wide = (int)Math.Max(2, Math.Min(data.Length, file.Number(dict, "VerticesPerRow", 2)));
                for (Corner[] above = null; Row(wide) is Corner[] row; above = row)
                    for (var i = 1; above != null && i < wide; i++)
                    {
                        Put(above[i - 1], above[i], row[i - 1]);
                        Put(above[i], row[i], row[i - 1]);
                    }
            }
            else
                for (PdfPiece last = null; ;)
                {
                    var turn = (int)Read(flag) & 3;
                    if (last == null) turn = 0;
                    int had = turn == 0 ? 0 : 4, inside = kind == 7 ? 4 : 0;
                    if (at + 2L * place * (12 - had + inside) > all) break;
                    // One that goes on from the last has a side of it for its first.
                    var round = Enumerable.Range(0, 12).Select(i => i < had ? last.Round[(3 * turn + i) % 12] : Spot()).ToArray();
                    var within = inside == 0 ? null : Enumerable.Range(0, inside).Select(_ => Spot()).ToArray();
                    var colours = Enumerable.Range(0, 4).Select(i => i < had / 2 ? last.Colours[(turn + i) % 4] : Colour()).ToArray();
                    Whole();
                    Add(last = new PdfPiece(round, within, colours));
                }

            int Bits(string what) => (int)Math.Max(0, Math.Min(32, file.Number(dict, what, 0)));
            void Whole() => at = (at + 7) / 8 * 8;
            Spot Spot() => new Spot(Decoded(place, 0), Decoded(place, 1));

            double Decoded(int bits, int which)
            {
                double said = Read(bits), low = decode.ElementAtOrDefault(2 * which), high = 2 * which + 1 < decode.Length ? decode[2 * which + 1] : 1;
                return bits == 0 ? low : low + said * (high - low) / (Math.Pow(2, bits) - 1);
            }

            double Read(int bits)
            {
                double said = 0;
                for (; bits > 0; bits--, at++) said = 2 * said + (at < all ? data[at >> 3] >> (int)(7 - (at & 7)) & 1 : 0);
                return said;
            }

            double[] Colour()
            {
                var said = new double[parts];
                for (var i = 0; i < parts; i++) said[i] = Decoded(light, 2 + i);
                return ink == null ? said : ink.Plain(said).parts ?? new double[0];
            }

            // The next corner, and which of the last triangle's sides it goes on from; null: there is none.
            Corner Next(out int turn)
            {
                turn = (int)Read(flag) & 3;
                if (at + 2 * place > all) return null;
                var corner = new Corner { At = Spot(), Colour = Colour() };
                Whole();
                return corner;
            }

            Corner[] Row(int wide)
            {
                var row = new Corner[wide];
                for (var i = 0; i < wide; i++)
                    if ((row[i] = Next(out _)) == null) return null;
                return row;
            }

            void Put(params Corner[] three) => Add(new PdfPiece(three.Select(one => one.At).ToArray(), null, three.Select(one => one.Colour).ToArray()));

            void Add(PdfPiece piece)
            {
                looking.GoOn();
                looking.Put(Pieces, piece, 150 + 16 * piece.Round.Length);
            }
        }

        private sealed class Corner
        {
            public Spot At;
            public double[] Colour;
        }

        /// <summary>
        /// The colour in a place, as it is written: of the last piece that lies there, or of the nearest where none does. null: none
        /// is near.
        /// </summary>
        public double[] At(Spot at)
        {
            if (_near == null) Part();
            double[] found = null;
            var off = double.PositiveInfinity;
            var near = _near[Cell(at.X, _box.X0, _box.Width) + _cells * Cell(at.Y, _box.Y0, _box.Height)];
            foreach (var isIn in new[] { true, false })
                for (int i = near.Count - 1, j = _wide.Count - 1; off > 0 && (i >= 0 || j >= 0);)
                {
                    _looking.GoOn();
                    var which = j < 0 || i >= 0 && near[i] > _wide[j] ? near[i--] : _wide[j--];
                    if (!isIn || _boxes[which].Has(at)) found = Pieces[which].At(at, _rows, ref off) ?? found;
                }
            return found;
        }

        private int Cell(double at, double from, double size)
        {
            return size > 0 ? (int)Math.Max(0, Math.Min(_cells - 1, (at - from) / size * _cells)) : 0;
        }

        private void Part()
        {
            _cells = (int)Math.Max(1, Math.Min(Cells, Math.Sqrt(Pieces.Count)));
            _rows = (int)Math.Max(Fewest, Rows / Math.Sqrt(_cells));
            _looking.Room(32L * Pieces.Count + 60L * _cells * _cells);
            _near = Enumerable.Range(0, _cells * _cells).Select(_ => new List<int>()).ToArray();
            _boxes = Pieces.Select(piece => Box.Of(piece.Round)).ToArray();
            _box = Box.Of(_boxes.SelectMany(box => new[] { new Spot(box.X0, box.Y0), new Spot(box.X1, box.Y1) }));
            for (var i = 0; i < _boxes.Length; i++)
            {
                _looking.GoOn();
                int x0 = Cell(_boxes[i].X0, _box.X0, _box.Width), x1 = Cell(_boxes[i].X1, _box.X0, _box.Width);
                int y0 = Cell(_boxes[i].Y0, _box.Y0, _box.Height), y1 = Cell(_boxes[i].Y1, _box.Y0, _box.Height);
                if ((x1 - x0 + 1) * (y1 - y0 + 1) > Wide) _looking.Put(_wide, i, 4);
                else
                    for (var cell = 0; cell < (x1 - x0 + 1) * (y1 - y0 + 1); cell++)
                        _looking.Put(_near[x0 + cell % (x1 - x0 + 1) + _cells * (y0 + cell / (x1 - x0 + 1))], i, 4);
            }
        }
    }

    /// <summary>A piece of a mesh: a triangle, or a patch with four bent sides.</summary>
    internal sealed class PdfPiece
    {
        /// <summary>Of the four rows of four handles a patch is bent by, those round it, from its first corner on, and those inside.</summary>
        private static readonly int[] Ring = { 0, 1, 2, 3, 7, 11, 15, 14, 13, 12, 8, 4 }, Within = { 5, 6, 10, 9 };

        /// <summary>Its corners, three, or twelve with the handles of its sides: corner, handle, handle, corner.</summary>
        public readonly Spot[] Round;

        /// <summary>The colour of each corner, as it is written.</summary>
        public readonly double[][] Colours;

        private readonly Spot[] _inside;
        private Spot[,] _grid;

        /// <param name="inside">The handles inside a patch, each next to a corner; null: they lie as its sides ask for.</param>
        public PdfPiece(Spot[] round, Spot[] inside, double[][] colours)
        {
            (Round, _inside, Colours) = (round, inside, colours);
        }

        /// <summary>The same as <see cref="Round"/>, going round the one way all of them do.</summary>
        public Spot[] Turned()
        {
            double round = 0;
            for (int i = 0, step = Round.Length == 3 ? 1 : 3; i < Round.Length; i += step)
            {
                Spot one = Round[i], other = Round[(i + step) % Round.Length];
                round += one.X * other.Y - one.Y * other.X;
            }
            return round < 0 ? new[] { Round[0] }.Concat(Round.Skip(1).Reverse()).ToArray() : Round;
        }

        /// <summary>The colour it has in a place; null: that is out of it, and farther than <paramref name="off"/>, 0 when it is in it.</summary>
        /// <param name="rows">As so many rows of so many squares a patch is looked at.</param>
        public double[] At(Spot at, int rows, ref double off)
        {
            double u = 0, v = 0;
            if (Round.Length == 3)
                return Weigh(at, Round[0], Round[1], Round[2], ref off, ref u, ref v) ? Mixed(1 - u - v, u, v) : null;
            var grid = _grid ?? (_grid = Grid(rows));
            double across = -1, up = 0;
            // The last of it that lies there, should it be folded.
            for (var i = rows - 1; i >= 0 && off > 0; i--)
                for (var j = rows - 1; j >= 0 && off > 0; j--)
                {
                    if (Weigh(at, grid[i, j], grid[i + 1, j], grid[i, j + 1], ref off, ref u, ref v)) (across, up) = (i + u, j + v);
                    if (Weigh(at, grid[i + 1, j + 1], grid[i, j + 1], grid[i + 1, j], ref off, ref u, ref v)) (across, up) = (i + 1 - u, j + 1 - v);
                }
            if (across < 0) return null;
            (across, up) = (across / rows, up / rows);
            return Mixed((1 - across) * (1 - up), (1 - across) * up, across * up, across * (1 - up));
        }

        /// <summary>Of its corners' colours each as much as it counts.</summary>
        private double[] Mixed(params double[] much)
        {
            var mixed = new double[Colours.Min(one => one.Length)];
            for (var i = 0; i < mixed.Length; i++)
                for (var corner = 0; corner < much.Length; corner++) mixed[i] += much[corner] * Colours[corner][i];
            return mixed;
        }

        /// <summary>
        /// How much the second and the third corner of a triangle count in a place, if that is less far out of it than of another.
        /// </summary>
        private static bool Weigh(Spot at, Spot first, Spot second, Spot third, ref double off, ref double two, ref double three)
        {
            double x = second.X - first.X, y = second.Y - first.Y, dx = third.X - first.X, dy = third.Y - first.Y, all = x * dy - dx * y;
            if (all == 0) return false; // it has no inside
            double one = ((at.X - first.X) * dy - dx * (at.Y - first.Y)) / all, other = (x * (at.Y - first.Y) - (at.X - first.X) * y) / all;
            double size = Math.Abs(all), away = 0;
            if (one < 0) away = -one * size / first.To(third);
            if (other < 0) away = Math.Max(away, -other * size / first.To(second));
            if (one + other > 1) away = Math.Max(away, (one + other - 1) * size / second.To(third));
            if (away >= off) return false;
            off = away;
            two = Math.Max(0, Math.Min(1, one));
            three = Math.Max(0, Math.Min(1 - two, other));
            return true;
        }

        /// <summary>The corners of the squares it is looked at as.</summary>
        private Spot[,] Grid(int rows)
        {
            var net = new Spot[16];
            for (var i = 0; i < Ring.Length; i++) net[Ring[i]] = Round[i];
            for (var i = 0; i < Within.Length; i++)
            {
                Spot On(int far) => Round[(3 * i + far) % 12];
                double Bent(Func<Spot, double> of) => (-4 * of(On(0)) + 6 * (of(On(1)) + of(On(11))) - 2 * (of(On(3)) + of(On(9))) +
                                                       3 * (of(On(4)) + of(On(8))) - of(On(6))) / 9;
                net[Within[i]] = _inside != null ? _inside[i] : new Spot(Bent(one => one.X), Bent(one => one.Y));
            }
            var much = Enumerable.Range(0, rows + 1).Select(i => (double)i / rows)
                .Select(t => new[] { (1 - t) * (1 - t) * (1 - t), 3 * t * (1 - t) * (1 - t), 3 * t * t * (1 - t), t * t * t }).ToArray();
            var grid = new Spot[rows + 1, rows + 1];
            for (var i = 0; i <= rows; i++)
                for (var j = 0; j <= rows; j++)
                {
                    double x = 0, y = 0;
                    for (var one = 0; one < net.Length; one++)
                    {
                        var counts = much[i][one / 4] * much[j][one % 4];
                        x += counts * net[one].X;
                        y += counts * net[one].Y;
                    }
                    grid[i, j] = new Spot(x, y);
                }
            return grid;
        }
    }
}
