using System;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>What is seen in one place: the paper, a colour, or something whose colour nobody can tell.</summary>
    internal struct PdfLook
    {
        /// <summary>From here on, of 1, a colour is white; and how different two may be, their three numbers together, and be one.</summary>
        private const float White = 0.98f;
        private const double Same = 0.2, SameAsPaper = 0.03, SameAsPaperRough = 0.2, SameThings = 0.01, Near = 0.02;

        /// <summary>
        /// So rough is a part of a picture at least, however even it is; and one that is half hidden by a mask, or a colour that comes
        /// of two in one of the rarer ways, which depends on whether they are mixed as lights or as inks.
        /// </summary>
        public const float Least = 0.01f, Mingled = 0.15f;
        private const float Uneven = 0.05f;
        private const double Farther = 1.5;

        /// <summary>Of a colour nobody can tell so little, of 1, isn't seen; and what is this near to all of it is all of it.</summary>
        private const float Little = 0.02f, Hair = 0.001f;

        /// <summary>A colour is known when it can't be more different from what it is taken for than half of that.</summary>
        private const double Known = 0.25;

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

        /// <summary>A number for the things that lie there one over the other, in which any picture is taken for any other.</summary>
        private int _things;
        private const int Picture = 1;

        /// <summary>
        /// How far what is seen there may be from the colour, all three numbers together: it is the mean of a part of a picture;
        /// 0: it is that very colour.
        /// </summary>
        public float Rough;

        /// <summary>
        /// How much of what lies under it isn't seen any more, 0 to 1, and how much of that a picture covers in this part of
        /// it, or a mask lets through; and in what way it is laid over that.
        /// </summary>
        public float Cover, Part;
        public PdfBlend Blend;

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
            look._things = Number(look._r, look._g, look._b);
            return look;
        }

        /// <summary>What a thing looks like by itself; a picture or a shade: one whose colour nobody can tell.</summary>
        public static PdfLook Of(PdfMark mark, int number)
        {
            var look = Of(mark.Ink, mark.Parts);
            if (!mark.IsBare && (!look.IsKnown || mark.Photo != null))
            {
                (look._r, look._g, look._b) = (Alone(number, 0), Alone(number, 1), Alone(number, 2));
                look._things = mark.Photo?.Ink != null ? Picture : Number(look._r, look._g, look._b);
            }
            look.Cover = (float)mark.Cover;
            look.Blend = mark.Blend;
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

        /// <summary>
        /// How dark it is, 0 to 1, as inks are: how far from white it is in the light it has least of; no number: nobody can tell.
        /// </summary>
        public double Dark => Unsure ? double.NaN : Name == null ? 1 - Math.Min(R, Math.Min(G, B)) : Math.Max(R, Math.Max(G, B));

        /// <summary>Nothing under it is seen.</summary>
        public bool Hides => Cover * Part >= 1 - Hair && Blend == PdfBlend.Normal && !Shy && !Unsure;

        public bool IsKnown => !float.IsNaN(R);

        public bool IsUneven => Rough > Uneven;

        /// <summary>The same as if it were in that very colour all over.</summary>
        public PdfLook Even
        {
            get
            {
                var look = this;
                look.Rough = 0;
                return look;
            }
        }

        /// <summary>Whether it is this very look, not one that only looks the same.</summary>
        public bool Is(PdfLook other)
        {
            return R.Equals(other.R) && G.Equals(other.G) && B.Equals(other.B) && _r == other._r && _g == other._g && _b == other._b &&
                   _things == other._things && Name == other.Name && Cover == other.Cover && Part == other.Part && Rough == other.Rough && Blend == other.Blend &&
                   Shy == other.Shy && Unsure == other.Unsure;
        }

        /// <summary>All that was put together as one, as that is laid; and as much of it as a mask lets through there.</summary>
        public PdfLook As(PdfGroup group, PdfLook let)
        {
            var look = this;
            look.Cover *= (float)group.Cover * let.Cover;
            look.Part *= let.Part;
            look.Blend = group.Blend;
            look.Unsure |= let.Unsure;
            look.Rough = Math.Max(look.Rough, let.Rough);
            return look;
        }

        /// <summary>How much a mask lets through where it looks like this: what is seen of anything there is as much as of that.</summary>
        public PdfLook Let(PdfMask mask)
        {
            var let = Paper;
            var much = mask.Lets(Unsure || mask.IsLight && Name != null ? float.NaN : mask.IsLight ? PdfBlends.Light((R, G, B)) : Cover * Part);
            // And if each thing in it let through what nothing else does: a gradient that goes on lets through what it does.
            var same = mask.IsLight ? PdfBlends.Light((_r, _g, _b)) : Cover;
            if (!mask.IsLost) same = mask.Lets(same);
            let.Rough = Rough;
            let.Unsure = float.IsNaN(much);
            let.Cover = same > 0 ? same : let.Unsure ? 1 : much;
            if (!let.Unsure && let.Cover > 0) let.Part = much / let.Cover;
            return let;
        }

        /// <summary>
        /// The same in the colour that comes of its own and of that of what it lies on, where the way it is laid mixes the two; from
        /// here on it is laid as a rule.
        /// </summary>
        public PdfLook Mixed(PdfLook under)
        {
            var seen = this;
            seen.Blend = PdfBlend.Normal;
            var (way, there) = (Blend, under.Cover * under.Part);
            if (way == PdfBlend.Normal || there <= 0) return seen;
            // White that only darkens changes nothing, nor does what only lightens change white. Yet where that is a part of a picture
            // the picture goes on as one.
            var isTold = Name == null || PdfBlends.IsForInks(way);
            bool idle = PdfBlends.NeedsDark(way) && IsPaper, kept = isTold && PdfBlends.KeepsWhite(way) && under.IsPaper;
            if (there >= 1 - Hair && (idle || kept))
            {
                seen = seen.In(under);
                if (idle && Rough == 0 || kept && under.Rough == 0)
                {
                    (seen._r, seen._g, seen._b, seen._things, seen.Rough) = (under._r, under._g, under._b, under._things, under.Rough);
                    return seen;
                }
            }
            else if (IsKnown && isTold && !under.Unsure && (Name == under.Name || under.IsPaper))
                (seen.R, seen.G, seen.B) = Mixed(way, (R, G, B), under.As(Name), there, Name != null);
            else if (there > Little)
            {
                // Whatever the other looks like, black that darkens is black: it is known what comes of them when black and white
                // under it would come to nearly the same.
                var (r, g, b) = Mixed(way, (R, G, B), (0, 0, 0), there, false);
                var (x, y, z) = Mixed(way, (R, G, B), (1, 1, 1), there, false);
                var isSame = Name == null && PdfBlends.IsForInks(way) && Math.Abs(r - x) + Math.Abs(g - y) + Math.Abs(b - z) <= Known;
                (seen.R, seen.G, seen.B) = isSame ? ((r + x) / 2, (g + y) / 2, (b + z) / 2) : (float.NaN, G, B);
            }
            var (red, green, blue, things) = isTold ? Together(way, this, under) : Both(way, Own, under.Own);
            (seen._r, seen._g, seen._b) = (Between(_r, red, under.Cover), Between(_g, green, under.Cover), Between(_b, blue, under.Cover));
            seen._things = Between(_things, things, under.Cover);
            var isRare = !under.IsPaper && way != PdfBlend.Multiply && way != PdfBlend.Darken;
            seen.Rough = Math.Max(Math.Max(seen.Rough, under.Rough), isRare ? Mingled : 0);
            return seen;
        }

        /// <summary>What comes of a colour in that way where so much of the other lies under it; and whether they are inks, from none on, not lights.</summary>
        private static (float, float, float) Mixed(PdfBlend way, (float r, float g, float b) own, (float r, float g, float b) other, float there, bool areInks)
        {
            float Turned(float part) => areInks ? 1 - part : part;
            var (r, g, b) = PdfBlends.Mixed(way, (Turned(own.r), Turned(own.g), Turned(own.b)), (Turned(other.r), Turned(other.g), Turned(other.b)));
            return (Between(own.r, Turned(r), there), Between(own.g, Turned(g), there), Between(own.b, Turned(b), there));
        }

        /// <summary>
        /// The colour of its own that comes of two things. Of a picture or a shade it may by chance be the very one that something
        /// else has, such as the darker of the two. So it is one more that nothing else has; yet that of one of them where the
        /// other changes nothing, whatever it lies with, and where nothing else than one of them can come of it.
        /// </summary>
        private static (float, float, float, int) Together(PdfBlend way, PdfLook over, PdfLook under)
        {
            (float r, float g, float b) own = (over._r, over._g, over._b), other = (under._r, under._g, under._b);
            if (over.IsPlain && under.IsPlain)
            {
                var (r, g, b) = PdfBlends.Mixed(way, own, other);
                return (r, g, b, Number(r, g, b));
            }
            if (over.IsPlain && Any.All(one => AreAsOne(PdfBlends.Mixed(way, own, one), one))) return under.Own;
            if (over.IsPlain && Any.All(one => AreAsOne(PdfBlends.Mixed(way, own, one), own))) return over.Own;
            if (under.IsPlain && Any.All(one => AreAsOne(PdfBlends.Mixed(way, one, other), one))) return over.Own;
            if (under.IsPlain && Any.All(one => AreAsOne(PdfBlends.Mixed(way, one, other), other))) return under.Own;
            return Both(way, over.Own, under.Own);
        }

        /// <summary>
        /// Black, white and two colours, neither as light nor as strong as the other: what is so with these is so with any.
        /// </summary>
        private static readonly (float r, float g, float b)[] Any = { (0, 0, 0), (1, 1, 1), (0.3f, 0.5f, 0.8f), (0.9f, 0.6f, 0.2f) };

        private static bool AreAsOne((float r, float g, float b) one, (float r, float g, float b) other)
        {
            return Math.Max(Math.Abs(one.r - other.r), Math.Max(Math.Abs(one.g - other.g), Math.Abs(one.b - other.b))) <= Little + Hair;
        }

        /// <summary>A colour that these two have together in that way, and nothing else.</summary>
        private static (float, float, float, int) Both(PdfBlend way, (float r, float g, float b, int things) one, (float r, float g, float b, int things) other)
        {
            float Part(float a, float b)
            {
                var much = 3.7f * a + 5.3f * b + 0.37f * (int)way;
                return 0.1f + 0.8f * (much - (float)Math.Floor(much));
            }
            return (Part(one.r, other.r), Part(one.g, other.g), Part(one.b, other.b), Number(one.things, other.things, (int)way));
        }

        private (float r, float g, float b, int things) Own => (_r, _g, _b, _things);

        private static int Number(int one, int other, int more)
        {
            unchecked
            {
                return ((one * 397 ^ other) * 397 ^ more) * 397 + 7;
            }
        }

        private static int Number(float r, float g, float b)
        {
            return Number((int)(r * 1000), (int)(g * 1000), (int)(b * 1000));
        }

        /// <summary>It is in one colour all over, and what it is known by is that.</summary>
        private bool IsPlain => Name == null && Math.Abs(R - _r) + Math.Abs(G - _g) + Math.Abs(B - _b) <= SameThings;

        /// <summary>Its colour as so much of that ink: of one of its own there is none on the paper.</summary>
        private (float, float, float) As(string name)
        {
            return name == Name ? (R, G, B) : (0, 0, 0);
        }

        /// <summary>What is seen where this lies on that, either of which may let something through.</summary>
        public PdfLook On(PdfLook under)
        {
            float mine = Cover * Part, below = under.Cover * under.Part;
            if (Hides || under.Cover <= 0) return this;
            if (Cover <= 0 || (Shy || Unsure) && !under.IsPaper) return under;
            var seen = Unsure ? this : under;
            seen.Cover = Cover + under.Cover - Cover * under.Cover;
            seen.Part = (mine + below - mine * below) / seen.Cover;
            if (Unsure) return seen;

            float covers = mine <= 0 ? 0 : mine / (mine + below - mine * below);
            if (IsKnown && (Name == under.Name || under.IsPaper))
            {
                var (r, g, b) = under.As(Name);
                (seen.Name, seen.R, seen.G, seen.B) = (Name, Between(r, R, covers), Between(g, G, covers), Between(b, B, covers));
                if (Name != null && Math.Max(seen.R, Math.Max(Math.Abs(seen.G), Math.Abs(seen.B))) <= Little) seen = seen.In(Paper);
            }
            else if (covers > Little) seen.R = float.NaN;
            var same = Cover / seen.Cover;
            (seen._r, seen._g, seen._b) = (Between(under._r, _r, same), Between(under._g, _g, same), Between(under._b, _b, same));
            seen._things = Between(under._things, _things, same);
            // What is seen through half of something else is half as rough; less than so much, which isn't known that well, stays.
            seen.Rough = Math.Max(Math.Max(under.Rough * (1 - covers), Rough * covers), Math.Min(Math.Max(under.Rough, Rough), Mingled));
            seen.Shy = false;
            return seen;
        }

        /// <summary>So much of the way from one number to another, either of which may be none that anybody can tell.</summary>
        private static float Between(float from, float to, float far)
        {
            return far <= Hair ? from : far >= 1 - Hair ? to : from + (to - from) * far;
        }

        private static int Between(int from, int to, float far)
        {
            return far <= Hair ? from : far >= 1 - Hair ? to : Number(from, to, (int)(far * 1000 + 0.5f));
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

        /// <summary>Whether they differ only in which picture lies there, with the same things over it and under it.</summary>
        public static bool AreTwoPictures(PdfLook a, PdfLook b)
        {
            return a._things == b._things && a.Rough > 0 && b.Rough > 0 && !AreOne(a, b);
        }

        /// <summary>
        /// Whether two look the same side by side: 1 yes, -1 no, 0 nobody can tell. A picture or a shade that goes on is the
        /// same whatever its colours are.
        /// </summary>
        public static int Alike(PdfLook a, PdfLook b)
        {
            bool paper = a.IsPaper, other = b.IsPaper;
            if (paper && other || a.Unsure == b.Unsure && AreOne(a, b)) return 1;
            if (a.Unsure || b.Unsure) return 0;
            if (a.IsKnown && b.IsKnown && a.Name == b.Name)
            {
                var isRough = a.Rough > 0 || b.Rough > 0;
                var most = paper || other ? isRough ? SameAsPaperRough : SameAsPaper : isRough ? Same + Mingled : Same;
                // Where a picture goes on in another, its own mirrored strip as a rule, the squares of these two begin elsewhere:
                // their means are as far from each other as both are rough, and no even one goes on in a rough one.
                if (AreTwoPictures(a, b)) most = Same + Farther * Math.Sqrt(Math.Max(0, a.Rough - Least) * Math.Max(0, b.Rough - Least));
                return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= most ? 1 : -1;
            }
            return paper || other ? -1 : 0;
        }
    }
}
