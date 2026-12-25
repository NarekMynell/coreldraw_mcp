using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>A mesh of small gradients, triangles or patches with bent sides: where these lie.</summary>
    internal static class PdfMesh
    {
        /// <summary>
        /// Each of them by its corners, three, or twelve when its sides are bent: corner, handle, handle, corner. All go round the
        /// same way. What the file has no data for isn't there.
        /// </summary>
        /// <param name="kind">4 triangles one after another, 5 rows of corners, 6 patches, 7 patches with handles inside them.</param>
        /// <param name="parts">How many numbers a corner's colour is written with.</param>
        public static List<Spot[]> Of(PdfFile file, PdfStream stream, int kind, int parts, Looking looking)
        {
            var pieces = new List<Spot[]>();
            var dict = stream?.Dict;
            int place = Bits("BitsPerCoordinate"), light = Bits("BitsPerComponent"), flag = kind == 5 ? 0 : Bits("BitsPerFlag");
            var decode = file.Numbers(dict?["Decode"], 4);
            if (decode == null || place == 0 || !(file.Read(stream) is byte[] data)) return pieces;
            long at = 0, all = 8L * data.Length;

            if (kind == 4)
                for (Spot[] last = null; Corner(out var turn) is Spot corner;)
                {
                    var next = turn != 0 && last != null ? new[] { last[turn == 1 ? 1 : 0], last[2], corner }
                        : Corner(out _) is Spot second && Corner(out _) is Spot third ? new[] { corner, second, third } : null;
                    if (next == null) break;
                    Put(last = next);
                }
            else if (kind == 5)
            {
                var wide = (int)Math.Max(2, Math.Min(data.Length, file.Number(dict, "VerticesPerRow", 2)));
                for (Spot[] above = null; Row(wide) is Spot[] row; above = row)
                    for (var i = 1; above != null && i < wide; i++)
                    {
                        Put(new[] { above[i - 1], above[i], row[i - 1] });
                        Put(new[] { above[i], row[i], row[i - 1] });
                    }
            }
            else
                for (Spot[] last = null; ;)
                {
                    var turn = (int)Next(flag) & 3;
                    if (last == null) turn = 0;
                    int had = turn == 0 ? 0 : 4, inside = kind == 7 ? 4 : 0;
                    if (at + 2L * place * (12 - had + inside) > all) break;
                    // One that goes on from the last has a side of it for its first.
                    var ring = Enumerable.Range(0, had).Select(i => last[(3 * turn + i) % 12]).ToList();
                    while (ring.Count < 12) ring.Add(Spot());
                    at += 2 * place * inside + (turn == 0 ? 4 : 2) * parts * light;
                    Whole();
                    Put(last = ring.ToArray());
                }
            return pieces;

            int Bits(string what) => (int)Math.Max(0, Math.Min(32, file.Number(dict, what, 0)));
            void Whole() => at = (at + 7) / 8 * 8;
            Spot Spot() => new Spot(decode[0] + Next(place) * (decode[1] - decode[0]) / (Math.Pow(2, place) - 1),
                                    decode[2] + Next(place) * (decode[3] - decode[2]) / (Math.Pow(2, place) - 1));

            double Next(int bits)
            {
                double said = 0;
                for (; bits > 0; bits--, at++) said = 2 * said + (at < all ? data[at >> 3] >> (int)(7 - (at & 7)) & 1 : 0);
                return said;
            }

            // The next corner, and which of the last triangle's sides it goes on from; null: there is none.
            Spot? Corner(out int turn)
            {
                turn = (int)Next(flag) & 3;
                if (at + 2 * place > all) return null;
                var spot = Spot();
                at += parts * light;
                Whole();
                return spot;
            }

            Spot[] Row(int wide)
            {
                var row = new Spot[wide];
                for (var i = 0; i < wide; i++)
                    if (Corner(out _) is Spot spot) row[i] = spot;
                    else return null;
                return row;
            }

            void Put(Spot[] piece)
            {
                looking.GoOn();
                double round = 0;
                for (int i = 0, step = piece.Length / 3 == 1 ? 1 : 3; i < piece.Length; i += step)
                {
                    Spot one = piece[i], other = piece[(i + step) % piece.Length];
                    round += one.X * other.Y - one.Y * other.X;
                }
                looking.Put(pieces, round < 0 ? new[] { piece[0] }.Concat(piece.Skip(1).Reverse()).ToArray() : piece, 32 + 16 * piece.Length);
            }
        }
    }
}
