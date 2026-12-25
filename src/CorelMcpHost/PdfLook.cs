using System;

namespace CorelMcp.Host
{
    /// <summary>What is seen in one place: the paper, a colour, or something whose colour nobody can tell.</summary>
    internal struct PdfLook
    {
        /// <summary>From here on, of 1, a colour is white; and how different two may be, their three numbers together, and be one.</summary>
        private const float White = 0.98f;
        private const double Same = 0.2, SameRough = 0.35, SameAsPaper = 0.06, SameAsPaperRough = 0.2, SameThings = 0.01, Near = 0.02;

        public static readonly PdfLook Paper = new PdfLook { R = 1, G = 1, B = 1, _r = 1, _g = 1, _b = 1, Cover = 1, Part = 1 };

        /// <summary>Where nothing lies yet of what is put together by itself.</summary>
        public static readonly PdfLook Nothing;

        /// <summary>A colour nobody can tell.</summary>
        public static readonly PdfLook Unknown = Of(PdfInk.Unknown, null);

        /// <summary>The colour in three numbers, and what these are of (<see cref="PdfInk.Look"/>); not numbers: nobody can tell.</summary>
        public string Name;
        public float R, G, B;

        /// <summary>
        /// What would be seen if each picture, each shade and each ink of its own were in one colour that nothing else has: the
        /// same where the same things lie one over the other, whatever they look like there.
        /// </summary>
        private float _r, _g, _b;

        /// <summary>The colour is the mean of a part of a picture.</summary>
        public bool Rough;

        /// <summary>
        /// How much of what lies under it isn't seen any more, 0 to 1, and how much of that a picture covers in this part of
        /// it; and whether it only darkens what lies under it.
        /// </summary>
        public float Cover, Part;
        public bool Darkens;

        /// <summary>It counts only where nothing else is; it may be that it isn't there at all.</summary>
        public bool Shy, Unsure;

        /// <summary>What a colour looks like.</summary>
        public static PdfLook Of(PdfInk ink, double[] parts)
        {
            var look = Paper;
            if (ink.IsBare(parts)) return look;
            var own = ink.Look(parts, out look.Name);
            look.R = float.NaN;
            if (own == null) return look;
            (look.R, look.G, look.B) = ((float)own[0], (float)own[1], (float)own[2]);
            (look._r, look._g, look._b) = look.Name == null ? (look.R, look.G, look.B) : (look.Tinted(0), look.Tinted(1), look.Tinted(2));
            return look;
        }

        /// <summary>What a thing looks like by itself; a picture or a shade: one whose colour nobody can tell.</summary>
        public static PdfLook Of(PdfMark mark, int number)
        {
            var look = Of(mark.Ink, mark.Parts);
            if (!mark.IsBare && (!look.IsKnown || mark.Photo != null))
                (look._r, look._g, look._b) = (Alone(number, 0), Alone(number, 1), Alone(number, 2));
            look.Cover = (float)mark.Cover;
            look.Darkens = mark.Darkens;
            look.Unsure = mark.Unsure;
            look.Shy = mark.Over && mark.Ink.Kind == "spot";
            return look;
        }

        /// <summary>One of the numbers of a colour that nothing else has.</summary>
        private static float Alone(int number, int which)
        {
            unchecked
            {
                var mixed = (uint)(number * 3 + which) * 2654435761;
                mixed = (mixed ^ mixed >> 15) * 2246822519;
                mixed = (mixed ^ mixed >> 13) * 3266489917;
                return 0.1f + 0.8f * ((mixed ^ mixed >> 16) & 0xffffff) / 0xffffff;
            }
        }

        /// <summary>One of the numbers of the colour that as much of an ink of its own, or of two or three, has.</summary>
        private float Tinted(int which)
        {
            var number = Name.GetHashCode();
            return 1 - (R * Alone(number, 3 * which) + G * Alone(number, 3 * which + 1) + B * Alone(number, 3 * which + 2)) / 3;
        }

        public bool IsPaper => !Unsure && Name == null && R >= White && G >= White && B >= White;

        /// <summary>How dark it is, 0 to 1; no number: nobody can tell.</summary>
        public double Dark => Unsure ? double.NaN : Name == null ? 1 - (0.299 * R + 0.587 * G + 0.114 * B) : Math.Max(R, Math.Max(G, B));

        /// <summary>Nothing under it is seen.</summary>
        public bool Hides => Cover * Part >= 1 && !Darkens && !Shy && !Unsure;

        private bool IsKnown => !float.IsNaN(R);

        /// <summary>Whether it is this very look, not one that only looks the same.</summary>
        public bool Is(PdfLook other)
        {
            return R.Equals(other.R) && G.Equals(other.G) && B.Equals(other.B) && _r == other._r && _g == other._g && _b == other._b &&
                   Name == other.Name && Cover == other.Cover && Part == other.Part && Rough == other.Rough && Darkens == other.Darkens &&
                   Shy == other.Shy && Unsure == other.Unsure;
        }

        /// <summary>All that was put together as one, as that is laid.</summary>
        public PdfLook As(PdfGroup group)
        {
            var look = this;
            look.Cover *= (float)group.Cover;
            look.Darkens = group.Darkens;
            look.Unsure |= group.Unsure;
            return look;
        }

        /// <summary>What is seen where this lies on that, which may let something through itself as long as it is a part of one thing.</summary>
        public PdfLook On(PdfLook under)
        {
            float mine = Cover * Part, below = under.Cover * under.Part;
            if (Hides || below <= 0) return this;
            // Nor does white that only darkens change anything, unless it is a part of a picture, which goes on as one.
            if (mine <= 0 || Darkens && IsPaper && !Rough && below >= 1) return under;
            var seen = under;
            if (Shy || Unsure)
            {
                if (!under.IsPaper) return under;
                seen = this;
            }
            seen.Cover = Cover + under.Cover - Cover * under.Cover;
            seen.Part = (mine + below - mine * below) / seen.Cover;
            if (Shy || Unsure) return seen;

            var darkens = Darkens;
            float Mixed(float own, float other, float share, float there) =>
                other + share * ((darkens ? own * (1 - there + there * other) : own) - other);
            float covers = mine / (mine + below - mine * below);
            if (under.IsPaper && Name != null) // an ink of its own: less of it on the paper
                (seen.Name, seen.R, seen.G, seen.B) = (Name, R * covers, G * covers, B * covers);
            else if (Name != under.Name) seen.R = float.NaN;
            else (seen.R, seen.G, seen.B) = (Mixed(R, under.R, covers, below), Mixed(G, under.G, covers, below), Mixed(B, under.B, covers, below));
            covers = Cover / seen.Cover;
            (seen._r, seen._g, seen._b) =
                (Mixed(_r, under._r, covers, under.Cover), Mixed(_g, under._g, covers, under.Cover), Mixed(_b, under._b, covers, under.Cover));
            seen.Rough |= Rough;
            return seen;
        }

        /// <summary>The same thing where it has that colour.</summary>
        public PdfLook In(PdfLook colour)
        {
            var look = this;
            (look.Name, look.R, look.G, look.B) = (colour.Name, colour.R, colour.G, colour.B);
            return look;
        }

        /// <summary>Whether two colours are so near that one can stand for both; null: there is nothing.</summary>
        public static bool AreNear(PdfLook? one, PdfLook? other)
        {
            if (!(one is PdfLook a && other is PdfLook b)) return one == null && other == null;
            return a.Name == b.Name && (a.IsKnown && b.IsKnown ? Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= Near
                : a.IsKnown == b.IsKnown);
        }

        /// <summary>Whether the same things lie there, whatever they look like.</summary>
        public static bool AreOne(PdfLook a, PdfLook b)
        {
            return Math.Abs(a._r - b._r) + Math.Abs(a._g - b._g) + Math.Abs(a._b - b._b) <= SameThings;
        }

        /// <summary>
        /// Whether two look the same side by side: 1 yes, -1 no, 0 nobody can tell. A picture or a shade that goes on is the
        /// same whatever its colours are.
        /// </summary>
        public static int Alike(PdfLook a, PdfLook b)
        {
            bool paper = a.IsPaper, other = b.IsPaper;
            if (paper && other || a.Unsure == b.Unsure && AreOne(a, b)) return 1;
            if (a.Unsure || b.Unsure) return paper || other ? 1 : 0;
            if (a.IsKnown && b.IsKnown && a.Name == b.Name)
            {
                var rough = a.Rough || b.Rough;
                var most = paper || other ? rough ? SameAsPaperRough : SameAsPaper : rough ? SameRough : Same;
                return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= most ? 1 : -1;
            }
            return paper || other ? -1 : 0;
        }
    }
}
