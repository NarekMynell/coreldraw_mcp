using System;
using System.Linq;
using CorelMcp.Host;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>The ways to lay one thing over another, and masks, which say how much of a thing is seen where.</summary>
    public sealed class PdfMaskTests : PdfTests
    {
        // ------------------------------------------------------------ ways

        private static (float, float, float) Three(string said)
        {
            var three = said.Split(' ').Select(one => float.Parse(one, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            return (three[0], three[1], three[2]);
        }

        /// <summary>One colour under and one over it, as MuPDF and PDFium both draw them; two such pairs.</summary>
        [Theory]
        [InlineData("Normal", "0.698 0.298 0.4", "0.2 0.8 0.6")]
        [InlineData("Compatible", "0.698 0.298 0.4", "0.2 0.8 0.6")]
        [InlineData("Multiply", "0.141 0.149 0.322", "0.18 0.478 0.059")]
        [InlineData("Screen", "0.757 0.647 0.878", "0.918 0.922 0.639")]
        [InlineData("Overlay", "0.278 0.298 0.761", "0.835 0.839 0.118")]
        [InlineData("Darken", "0.2 0.298 0.4", "0.2 0.6 0.098")]
        [InlineData("Lighten", "0.698 0.498 0.8", "0.898 0.8 0.6")]
        [InlineData("ColorDodge", "0.663 0.71 1", "1 1 0.247")]
        [InlineData("ColorBurn", "0 0 0.498", "0.5 0.5 0")]
        [InlineData("HardLight", "0.518 0.298 0.639", "0.361 0.839 0.278")]
        [InlineData("SoftLight", "0.298 0.396 0.769", "0.843 0.702 0.137")]
        [InlineData("Difference", "0.498 0.2 0.4", "0.698 0.2 0.502")]
        [InlineData("Exclusion", "0.616 0.498 0.557", "0.737 0.443 0.58")]
        [InlineData("Hue", "0.843 0.243 0.396", "0.102 0.902 0.635")]
        [InlineData("Saturation", "0.282 0.478 0.682", "0.831 0.608 0.231")]
        [InlineData("Color", "0.71 0.31 0.412", "0.235 0.835 0.635")]
        [InlineData("Luminosity", "0.188 0.486 0.788", "0.863 0.565 0.063")]
        public void Each_way_makes_of_two_colours_what_other_programs_do(string name, string one, string other)
        {
            var way = PdfBlends.Of(name).Value;
            foreach (var (own, under, made) in new[] { ("0.7 0.3 0.4", "0.2 0.5 0.8", one), ("0.2 0.8 0.6", "0.9 0.6 0.1", other) })
            {
                var (r, g, b) = PdfBlends.Mixed(way, Three(own), Three(under));
                var (x, y, z) = Three(made);
                Assert.True(Math.Abs(r - x) < 0.008 && Math.Abs(g - y) < 0.008 && Math.Abs(b - z) < 0.008, $"{name}: {r} {g} {b}, not {made}");
            }
        }

        [Fact]
        public void What_leaves_white_white_and_what_white_leaves_as_it_is()
        {
            var some = new[] { "0 0 0", "0.3 0.3 0.3", "1 1 1", "0.8 0.3 0.1", "0.1 0.9 0.6", "0 0 1" }.Select(Three).ToArray();
            (float, float, float) white = (1, 1, 1);
            bool Same((float, float, float) one, (float, float, float) other) =>
                Math.Abs(one.Item1 - other.Item1) + Math.Abs(one.Item2 - other.Item2) + Math.Abs(one.Item3 - other.Item3) < 0.001;
            foreach (PdfBlend way in Enum.GetValues(typeof(PdfBlend)))
            {
                Assert.Equal(some.All(one => Same(PdfBlends.Mixed(way, one, white), white)), PdfBlends.KeepsWhite(way));
                Assert.Equal(some.All(one => Same(PdfBlends.Mixed(way, white, one), one)), PdfBlends.NeedsDark(way));
            }
            Assert.Null(PdfBlends.Of("Colour"));
            Assert.Null(PdfBlends.Of("3"));
            Assert.Null(PdfBlends.Of(null));
        }

        private const string Here = " 0 10 40 20 re f ", On = " -3 10 40 20 re f ", Past = " -3 10 3 20 re f ";
        private const string Black = "0 0 0 1 k", White = "0 0 0 0 k", Cyan = "1 0 0 0 k", Pink = "/Pink cs 1 scn";

        private const string Sheet = "1 g -3 -3 96 56 re f ";

        /// <summary>A card with a thing on another, laid in that way; /Inner is a drawing in the drawing.</summary>
        private string Laid(string way, string drawing, string group = "", string inner = "")
        {
            var made = Card(drawing, "/ExtGState << /Way << /BM /" + way + " >> /Plain << /BM /Normal >> /Half << /ca 0.5 >> >> " +
                                     "/ColorSpace << /Pink [/Separation /Pink /DeviceCMYK 9 0 R] >> /XObject << /Inner 5 0 R /Outer 6 0 R >>");
            made.Stream("/Subtype /Form /BBox [-9 -9 99 59] /Group << /S /Transparency " + group + " >>", inner);
            made.Stream("/Subtype /Form /BBox [-9 -9 99 59] /Group << /S /Transparency /I true >>", "/Half gs /Inner Do");
            return Cut(made);
        }

        [Fact]
        public void On_the_bare_paper_each_is_what_it_is_by_itself()
        {
            // Nothing lies there yet to mix with: only once all of it is put together is it laid on the paper.
            foreach (PdfBlend way in Enum.GetValues(typeof(PdfBlend)))
            {
                foreach (var colour in new[] { Black, "1 0 0 rg", Pink }) Assert.Equal((way, "ends"), (way, Laid(way.ToString(), "/Way gs " + colour + Here)));
                Assert.Equal((way, way == PdfBlend.Difference || way == PdfBlend.Exclusion ? "" : "nothing is drawn on it"),
                    (way, Laid(way.ToString(), "/Way gs " + White + Here)));
            }
            // As true of the twenty thousandth thing as of the first, for all that lies there by then is put together at times.
            var many = "0 g" + string.Concat(Enumerable.Repeat(" -3 40 9 1 re f", 20100)) + " /Way gs " + Black + Here;
            Assert.Equal("ends", Laid("Screen", many));
            Assert.Equal("", Laid("Screen", Sheet + many));
        }

        [Theory]
        // on a white field nothing is seen of what only lightens, or takes its light or its strength from what it lies on
        [InlineData("Screen", Sheet, Black + Here, "")]
        [InlineData("Lighten", Sheet, Black + Here, "")]
        [InlineData("Overlay", Sheet, Black + Here, "")]
        [InlineData("SoftLight", Sheet, Black + Here, "")]
        [InlineData("ColorDodge", Sheet, Black + Here, "")]
        [InlineData("ColorBurn", Sheet, "0.5 g" + Here, "")]
        [InlineData("Hue", Sheet, Black + Here, "")]
        [InlineData("Saturation", Sheet, Black + Here, "")]
        [InlineData("Color", Sheet, Black + Here, "")]
        [InlineData("HardLight", Sheet, Black + Here, "ends")]
        [InlineData("HardLight", Sheet, "0.6 g" + Here, "")] // it is twice as light
        [InlineData("Luminosity", Sheet, Black + Here, "ends")]
        [InlineData("Luminosity", Sheet, "1 0 0 rg" + Here + "/Plain gs 0.3 g" + Past, "")] // as light as the red is
        [InlineData("Difference", Sheet, White + Here, "ends")] // of white on white comes black
        [InlineData("Difference", Sheet, Black + Here, "")]
        [InlineData("Exclusion", Sheet, White + Here, "ends")]
        [InlineData("Screen", "0.98 g -3 -3 96 56 re f ", Black + Here, "")] // as good as white
        // on a colour
        [InlineData("Screen", Blue, Black + Here, "")]
        [InlineData("Screen", Blue, White + Here, "changes")]
        [InlineData("Lighten", Blue, "0 0 0 0.6 k" + Here, "changes")] // its red is none
        [InlineData("Lighten", Blue, Black + Here, "")]
        [InlineData("Darken", Blue, "0 0 0 0.05 k" + Here, "")]
        [InlineData("Multiply", Blue, "0 0 0 0.6 k" + Here, "changes")]
        [InlineData("Multiply", Blue, White + Here, "")]
        [InlineData("ColorBurn", Blue, White + Here, "")]
        [InlineData("Hue", Blue, Black + Here, "changes")] // it takes the colour out
        [InlineData("Color", Blue, Black + Here, "changes")]
        [InlineData("Luminosity", Blue, Black + Here, "changes")]
        [InlineData("Luminosity", Blue, "0 0.4 1 rg" + Here, "")]
        [InlineData("Difference", Blue, Black + Here, "")]
        [InlineData("Difference", Blue, White + Here, "changes")]
        [InlineData("Shine", Blue, Black + Here, "changes")] // nobody knows that way: as a rule
        // half of it there, half of the paper seen through it
        [InlineData("Screen", "/Half gs 0 g" + On, Black + Here, "changes")]
        [InlineData("Multiply", "/Half gs 0 g" + On, White + Here, "")]
        // an ink of its own in the ways that go ink by ink
        [InlineData("Screen", Sheet, Pink + Here, "")]
        [InlineData("Multiply", "/Pink cs 0.5 scn" + On, "/Pink cs 0.5 scn" + Here + "/Plain gs 0.75 scn" + Past, "")]
        [InlineData("Multiply", "/Pink cs 0.5 scn" + On, "/Pink cs 0.5 scn" + Here, "changes")]
        [InlineData("Screen", "/Pink cs 0.5 scn" + On, "/Pink cs 0.5 scn" + Here + "/Plain gs 0.25 scn" + Past, "")]
        // and in the others, or with another colour: nobody can tell, unless nothing of the other is left
        [InlineData("Hue", Sheet, Pink + Here, "ends")] // where it is an ink by itself no other way than the usual is known for it
        [InlineData("Difference", "/Pink cs 0.5 scn" + On, "/Pink cs 0.5 scn" + Here, "may change")]
        [InlineData("Multiply", "/Pink cs 1 scn" + On, "0 0 0 0.5 k" + Here, "may change")]
        [InlineData("Multiply", "/Pink cs 1 scn" + On, Black + Here + "/Plain gs " + Black + Past, "")]
        [InlineData("Multiply", "/Pink cs 1 scn" + On, White + Here, "")]
        [InlineData("Screen", "/Pink cs 1 scn" + On, White + Here + "/Plain gs " + White + Past, "")]
        [InlineData("Luminosity", "/Pink cs 1 scn" + On, "0 0 0 0.5 k" + Here + "/Plain gs 0 0 0 0.5 k" + Past, "may change")]
        public void What_is_laid_in_one_of_the_ways_looks_as_that_makes_it(string way, string under, string drawing, string told)
        {
            Assert.Equal(told, Laid(way, under + "/Way gs " + drawing));
        }

        [Theory]
        // what is in a group mixes with what lies under all of it too, unless it stands apart
        [InlineData("/Inner", "", "", "")]
        [InlineData("/Half gs /Inner", "", "", "")]
        [InlineData("/Half gs /Inner", "/I true", "", "changes")]
        [InlineData("/Inner", "/I true", "", "changes")]
        [InlineData("/Outer", "", "", "changes")] // what that is in stands apart
        // each thing in it takes the place of the others, and mixes only with what lies under all of them
        [InlineData("/Inner", "", Black + On, "")]
        [InlineData("/Inner", "/K true", Black + On, "changes")]
        [InlineData("/Inner", "/K true", Black + Here, "")]
        [InlineData("/Inner", "/K true /I true", Black + Here, "changes")]
        public void What_a_group_is_put_on_mixes_with_what_is_in_it(string name, string group, string inner, string told)
        {
            // White that only darkens, on a blue ground.
            Assert.Equal(told, Laid("Multiply", Blue + name + " Do", group, inner + " /Way gs " + White + Here));
        }

        [Theory]
        // a picture goes on as one, white or not, whatever lies on it and whatever it lies on
        [InlineData("Screen", "/Photo Do /Way gs 0 0.6 0.2 rg", "/Part Do")]
        [InlineData("Multiply", Blue, "/Way gs /Photo Do")]
        [InlineData("Darken", "/Photo Do /Way gs " + Cyan, "/Part Do")]
        public void A_picture_that_is_white_in_parts_is_one_thing(string way, string first, string then)
        {
            var made = Card(first + (then.StartsWith("/Part") ? " -3 -3 96 56 re f" : " " + then), "/ExtGState << /Way << /BM /" + way + " >> >> /XObject << /Photo 5 0 R >>");
            made.Stream("/Subtype /Form /BBox [-9 -9 99 59] /Resources << /XObject << /Dots 6 0 R >> >>", "96 0 0 56 -3 -3 cm /Dots Do");
            // Red up to the cut line, white past it.
            made.Stream("/Subtype /Image /ColorSpace /DeviceRGB /Width 256 /Height 8 /BitsPerComponent 8 ",
                Enumerable.Range(0, 256 * 8 * 3).Select(i => (byte)(i % 3 == 0 || i / 3 % 256 < 8 ? 255 : 0)).ToArray());
            Assert.Equal("", Cut(made));
        }

        [Theory]
        [InlineData("Darken", 20, 60, 80)]
        [InlineData("Lighten", 240, 230, 220)]
        public void One_that_ends_on_another_is_seen_to_whichever_is_the_darker(string way, byte r, byte g, byte b)
        {
            for (var before = 0; before < 20; before++) // what comes before them gives them other numbers
            {
                var made = Card(string.Concat(Enumerable.Repeat("q 9 0 0 2 -4 45 cm /Under Do Q ", before)) +
                    "q 99 0 0 59 -4 -4 cm /Under Do Q /Way gs q 40 0 0 20 0 10 cm /Over Do Q",
                    "/ExtGState << /Way << /BM /" + way + " >> >> /XObject << /Under 5 0 R /Over 6 0 R >>");
                foreach (var colour in new[] { new byte[] { 150, 140, 128 }, new[] { r, g, b } })
                    made.Stream("/Subtype /Image /ColorSpace /DeviceRGB /Width 1 /Height 1 /BitsPerComponent 8 ", colour);
                Assert.Equal((before, "changes"), (before, Cut(made)));
            }
        }

        [Fact]
        public void What_ways_that_look_only_at_how_light_it_is_make_of_a_picture_is_like_nothing_else()
        {
            for (var light = 20; light < 95; light++) // one of these is as light as what the picture is known by
            {
                var made = Card("q 40 0 0 20 0 10 cm /Photo Do Q 0." + light + " g" + Past + "/Way gs 0 g" + On,
                    "/ExtGState << /Way << /BM /Color >> >> /XObject << /Photo 5 0 R >>");
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray /Width 1 /Height 1 /BitsPerComponent 8 ", new byte[] { 0 });
                Assert.Equal((light, "changes"), (light, Cut(made)));
            }
        }

        [Theory]
        [InlineData("Saturation", "0.1 0.6 0.2")]
        [InlineData("Saturation", "0.9 0.6 0.2")]
        [InlineData("Hue", "0.3 0.5 0.8")]
        [InlineData("Color", "0.3 0.5 0.8")]
        [InlineData("Color", "0.9 0.6 0.2")]
        [InlineData("Luminosity", "0.47 0.47 0.47")]
        public void What_leaves_some_colours_as_they_are_changes_a_picture_all_the_same(string way, string colour)
        {
            // Each is as strong, as light or of the same hue as one of those that such a way is tried with.
            var made = Card("q 43 0 0 20 -3 10 cm /Photo Do Q /Way gs " + colour + " rg" + Here, "/ExtGState << /Way << /BM /" + way + " >> >> /XObject << /Photo 5 0 R >>");
            made.Stream("/Subtype /Image /ColorSpace /DeviceRGB /Width 1 /Height 1 /BitsPerComponent 8 ", new byte[] { 0, 230, 255 });
            Assert.Equal("changes", Cut(made));
        }

        [Fact]
        public void Of_several_ways_the_first_that_is_known_counts()
        {
            string By(string ways) => Cut(Card(Blue + "/Way gs " + White + Here, "/ExtGState << /Way << /BM " + ways + " >> >>"));
            Assert.Equal("", By("[/Shine /Multiply /Normal]"));
            Assert.Equal("changes", By("[/Shine /Normal /Multiply]"));
            Assert.Equal("changes", By("[/Shine]"));
            Assert.Equal("", By("[/Multiply]"));
        }

        // ------------------------------------------------------------ masks

        private const string Light = "/S /Luminosity", Covers = "/S /Alpha", Whole = " -9 -9 108 68 re f ";

        /// <summary>
        /// A card whose /Soft is a mask with a drawing of its own, and /Plain takes it off; beside it /F6, a drawing in the drawing,
        /// and what else is needed.
        /// </summary>
        private static PdfMade Masked(string drawing, string how, string mask, string inner = "", string group = "/CS /DeviceGray",
            string shade = "/ShadingType 2 /ColorSpace /DeviceGray /Coords [0 0 1 0]", string room = "-9 -9 99 59")
        {
            const string box = "/Subtype /Form /BBox [-9 -9 99 59] /Group << /S /Transparency >>";
            var made = Card(drawing, "/ExtGState << /Soft << /SMask << " + how + " /G 5 0 R >> >> /Plain << /SMask /None /ca 1 /BM /Normal >> " +
                "/Half << /ca 0.5 /CA 0.5 >> /Dark << /BM /Multiply >> /Other << /SMask << /S /Luminosity /G 7 0 R >> >> >> " +
                "/XObject << /F6 6 0 R >> /Shading << /Fade << " + shade + " >> >> /ColorSpace << /Pink [/Separation /Pink /DeviceCMYK 9 0 R] " +
                "/Seven [/ICCBased << /N 7 >>] >>");
            made.Stream("/Subtype /Form /BBox [" + room + "] /Group << /S /Transparency " + group + " >>", mask);
            made.Stream(box, inner);
            made.Stream(box, inner);
            return made;
        }

        [Theory]
        // as light as it is, so much is seen
        [InlineData("/Soft gs " + Cyan + On, Light, "1 g" + On, "")]
        [InlineData("/Soft gs " + Cyan + On, Light, "1 g" + Here, "ends")]
        [InlineData("/Soft gs " + Cyan + Here, Light, "1 g" + Whole, "ends")]
        [InlineData("/Soft gs " + Cyan + On, Light, "0 g" + Here, "")] // nothing of it is seen
        [InlineData("/Soft gs " + Cyan + On, Light, "1 g -1 10 40 20 re f", "short 1 mm")]
        [InlineData("/Soft gs " + Cyan + Here + "/Plain gs 0.5 0 0 0 k" + Past, Light, "0.5 g" + Whole, "")]
        [InlineData("/Soft gs " + Cyan + Here + "/Plain gs " + Cyan + Past, Light, "0.5 g" + Whole, "changes")]
        [InlineData(Blue + "/Soft gs " + Black + On, Light, "1 g" + Here, "changes")]
        [InlineData(Blue + "/Soft gs " + Black + On, Light, "1 g 5 10 20 20 re f", "")]
        [InlineData("/Soft gs " + Cyan + On, Light, "1 0 0 rg" + On, "")]
        [InlineData("/Soft gs " + Cyan + On + "/Plain gs 0.3 0 0 0 k" + Past, Light, "1 0 0 rg" + Here, "")] // red is 0.3 light
        // what lies under it is black, or what it says
        [InlineData("/Soft gs " + Cyan + On, Light + " /BC [1]", "0 g" + Here, "changes")]
        [InlineData("/Soft gs " + Cyan + On, Light + " /BC [1]", "1 g" + Here, "")]
        [InlineData("/Soft gs " + Cyan + On, Light + " /BC [0]", "1 g" + Here, "ends")]
        // as much as it covers
        [InlineData("/Soft gs " + Cyan + On, Covers, "0 g" + On, "")]
        [InlineData("/Soft gs " + Cyan + On, Covers, "0 g" + Here, "ends")]
        [InlineData("/Soft gs " + Cyan + On, Covers, "", "")]
        [InlineData("/Soft gs " + Cyan + Here + "/Plain gs 0.5 0 0 0 k" + Past, Covers, "/Half gs 1 g" + Whole, "")]
        [InlineData("/Soft gs " + Cyan + Here + "/Plain gs 0.75 0 0 0 k" + Past, Covers, "/Half gs 1 g" + Whole + Whole, "")]
        // something else is made of that
        [InlineData("/Soft gs " + Cyan + On, Light + " /TR << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>", "1 g" + Here, "changes")]
        [InlineData("/Soft gs " + Cyan + On, Light + " /TR << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>", "0 g" + Here, "")]
        [InlineData("/Soft gs " + Cyan + On, Covers + " /TR << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>", "0 g" + Here, "changes")]
        [InlineData("/Soft gs " + Cyan + On, Light + " /TR /Identity", "1 g" + Here, "ends")]
        [InlineData("/Soft gs " + Cyan + On, Light + " /TR << /FunctionType 4 /Domain [0 1] /Range [0 1] >>", "1 g" + Whole, "")]
        [InlineData("/Soft gs " + Cyan + Here, Light + " /TR << /FunctionType 4 /Domain [0 1] /Range [0 1] >>", "1 g" + Whole, "may change")] // no program
        // it lies where what it is set for lies, and is taken off again
        [InlineData("q 1 0 0 1 3 0 cm /Soft gs Q " + Cyan + On, Light, "1 g" + Here, "")]
        [InlineData("q 1 0 0 1 3 0 cm /Soft gs " + Cyan + " -6 10 40 20 re f Q", Light, "1 g -3 10 40 20 re f", "ends")]
        [InlineData("/Soft gs q 1 0 0 1 3 0 cm " + Cyan + " -6 10 40 20 re f Q", Light, "1 g" + On, "")]
        [InlineData("/Soft gs /Plain gs " + Cyan + On, Light, "1 g" + Here, "")]
        // where it bends, and what ends beside that
        [InlineData("/Soft gs " + Cyan + On, Light, "1 g 0 20 m 0 25.5228 4.4772 30 10 30 c 15.5228 30 20 25.5228 20 20 c 20 14.4772 15.5228 10 10 10 c " +
                                                    "4.4772 10 0 14.4772 0 20 c f", "")]
        // what cannot be told
        [InlineData("/Soft gs " + Cyan + On, Light, "/Pink cs 1 scn" + On, "")]
        [InlineData("/Soft gs " + Cyan + Here, Light, "/Pink cs 1 scn" + On, "may change")]
        [InlineData(Blue + "/Soft gs " + Black + Here, Light, "/Pink cs 1 scn" + On, "")] // it is left at that
        [InlineData("/Soft gs " + Cyan + " 0 10 0.2 20 re f", Light, "/Pink cs 1 scn" + On, "may change")]
        public void A_mask_says_how_much_of_a_thing_is_seen(string drawing, string how, string mask, string told)
        {
            Assert.Equal(told, Cut(Masked(drawing, how, mask)));
        }

        [Theory]
        // from light to dark, towards the cut and out into the bleed
        [InlineData("/Coords [20 0 -3 0]", "")]
        [InlineData("/Coords [20 0 0 0]", "")] // it is all gone at the cut
        [InlineData("/Coords [-3 0 40 0]", "")]
        [InlineData("/Coords [0 0 40 0]", "ends")] // it begins there, light
        [InlineData("/Coords [-9 0 40 0]", "")]
        [InlineData("/Coords [0 10 0 30] /Extend [true true]", "")] // along the side
        [InlineData("/Coords [0 10 0 30] /Extend [true true] /BBox [0 0 90 50]", "ends left from 10 to 29 mm")] // at its end hardly any is left
        public void What_fades_away_through_a_mask_does_not_end(string where, string told)
        {
            var shade = "/ShadingType 2 /ColorSpace /DeviceGray /Function << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >> " + where;
            foreach (var colour in new[] { Cyan, Pink, "/Seven cs 1 0 0 0 0 0 0 scn" })
                Assert.Equal(told, Cut(Masked("/Soft gs " + colour + On, Light, "/Fade sh", shade: shade)));
        }

        [Fact]
        public void Two_masks_are_not_one_however_alike_they_are_drawn()
        {
            // Each is a gradient along the side, one light where the other is dark; what is seen through them is black.
            const string shade = "/ShadingType 2 /ColorSpace /DeviceGray /Coords [0 10 0 30] /Extend [true true] " +
                "/Function << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>";
            var drawing = "q /Soft gs " + Black + Here + "Q q /Other gs " + Black + Past + "Q";
            Assert.Equal("changes left from 10 to 19 mm; left from 21 to 30 mm",
                Cut(Masked(drawing, Light, "/Fade sh", "1 0 0 -1 0 40 cm /Fade sh", shade: shade)));
            Assert.Equal("", Cut(Masked(drawing, Light, "/Fade sh", "/Fade sh", shade: shade)));
        }

        [Theory]
        // all of a group at once: the black in it lies under the blue
        [InlineData(Blue + "/Soft gs /F6 Do", "0.5 g" + Whole, Black + Here + "1 0.6 0 0 k" + On, "")]
        [InlineData(Blue + "/Soft gs " + Black + Here + "1 0.6 0 0 k" + On, "0.5 g" + Whole, "", "changes")]
        [InlineData(Blue + "/Soft gs /F6 Do", "1 g" + Here, Black + On, "changes")]
        [InlineData(Blue + "/Soft gs /F6 Do", "0 g" + Whole, Black + Here, "")]
        [InlineData("/Soft gs /Half gs /F6 Do /Plain gs 0.25 0 0 0 k" + Past, "0.5 g" + Whole, Cyan + Here, "")]
        [InlineData("/Soft gs /Dark gs /F6 Do", "0.5 g" + Whole, Cyan + Here, "ends")]
        [InlineData(Blue + "/Soft gs /Dark gs /F6 Do", "0.5 g" + Whole, White + Here, "")]
        // a line round a shape and what is in it
        [InlineData("/Soft gs 1 0 0 0 k 0 1 0 0 K 10 w 0 10 40 20 re B", "0.5 g" + Whole, "", "")]
        // and what is seen through one is laid as it is said
        [InlineData(Blue + "/Soft gs /Dark gs " + White + Here, "1 g" + Whole, "", "")]
        [InlineData(Blue + "/Soft gs /Dark gs " + Black + Here, "1 g" + Whole, "", "changes")]
        [InlineData("/Soft gs /Half gs " + Cyan + Here + "/Plain gs 0.25 0 0 0 k" + Past, "0.5 g" + Whole, "", "")]
        public void It_is_put_on_what_is_whole(string drawing, string mask, string inner, string told)
        {
            Assert.Equal(told, Cut(Masked(drawing, Light, mask, inner)));
        }

        [Fact]
        public void One_may_be_drawn_with_another_or_with_itself()
        {
            // The inner one is light only inside the page.
            Assert.Equal("ends", Cut(Masked("/Soft gs " + Cyan + On, Light, "/Other gs 1 g" + On, "1 g" + Here)));
            Assert.Equal("", Cut(Masked("/Soft gs " + Cyan + On, Light, "/Other gs 1 g" + On, "1 g" + On)));
            Assert.Equal("", Cut(Masked("/Soft gs " + Cyan + On, Light, "/Soft gs 1 g" + On)));
            Assert.Equal("ends", Cut(Masked("/Soft gs " + Cyan + On, Light, "/Soft gs 1 g" + Here)));
            // And each time a little smaller, for ever.
            Assert.Contains("nested too deep", Assert.Throws<System.IO.InvalidDataException>(
                () => Cut(Masked("/Soft gs " + Cyan + On, Light, "0.9 0 0 0.9 0 0 cm /Soft gs 1 g" + On))).Message);
        }

        [Fact]
        public void Only_what_its_frame_holds_of_it_is_there()
        {
            Assert.Equal("ends", Cut(Masked("/Soft gs " + Cyan + On, Light, "1 g" + Whole, room: "0 0 90 50")));
            Assert.Equal("changes", Cut(Masked("/Soft gs " + Cyan + On, Light + " /BC [1]", "0 g" + Whole, room: "0 0 90 50")));
        }

        [Fact]
        public void A_picture_with_a_mask_of_its_own_is_seen_through_no_other()
        {
            PdfMade Pictured(string own)
            {
                var made = Card("/Soft gs q 43 0 0 20 -3 10 cm /Photo Do Q", "/ExtGState << /Soft << /SMask << /S /Luminosity /G 5 0 R >> >> >> " +
                                                                            "/XObject << /Photo 6 0 R >>");
                made.Stream("/Subtype /Form /BBox [0 0 90 50] /Group << /S /Transparency /CS /DeviceGray >>", "1 g" + Whole);
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray /Width 8 /Height 8 /BitsPerComponent 8 " + own, new byte[64]);
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray /Width 8 /Height 8 /BitsPerComponent 8 ", Enumerable.Repeat((byte)255, 64).ToArray());
                return made;
            }
            Assert.Equal("ends", Cut(Pictured("")));
            Assert.Equal("", Cut(Pictured("/SMask 7 0 R")));
        }

        [Fact]
        public void What_is_in_one_is_the_files_too()
        {
            // Its letters and its pictures are looked at, its colours are none that anything is printed in.
            var made = Masked("/Soft gs " + Cyan + " 10 10 20 20 re f", Light, "1 0 0 rg" + Whole + "q 9 0 0 9 9 9 cm /Photo Do Q BT /Letters 9 Tf (A) Tj ET");
            var mask = "1 0 0 rg" + Whole + "q 9 0 0 9 9 9 cm /Photo Do Q BT /Letters 9 Tf (A) Tj ET";
            made.Change(5, "<< /Subtype /Form /BBox [-9 -9 99 59] /Group << /S /Transparency /CS /DeviceRGB >> /Resources << /XObject << /Photo 8 0 R >> " +
                           "/Font << /Letters << /BaseFont /Somewhere /Subtype /TrueType >> >> >> /Length " + mask.Length + " >>\nstream\n" + mask + "\nendstream");
            made.Stream("/Subtype /Image /ColorSpace /DeviceGray /Width 8 /Height 8 /BitsPerComponent 8 ", new byte[20]);
            var said = Look(made);
            Assert.Equal("cmyk 1", Inks(said));
            Assert.Contains("the data of a picture is damaged", All(said));
            Assert.Contains("letters that aren't in the file, so a printer without them puts others: Somewhere", All(said));
        }

        [Fact]
        public void One_that_is_not_there_is_told()
        {
            var made = Card("/Soft gs " + Cyan + On, "/ExtGState << /Soft << /SMask << /S /Luminosity /G 9 0 R >> >> >>");
            Assert.Contains("a mask that isn't in the file (1)", All(Look(made)));
        }

        [Fact]
        public void A_page_that_is_one_picture_is_looked_at_through_one_that_lets_all_through()
        {
            // White from a bit inside the cut on, which is no edge of anything the file knows of.
            byte[] Dots() => Enumerable.Range(0, 384 * 224).Select(i => (byte)(i % 384 < 13 ? 255 : 90)).ToArray();
            PdfMade Pictured(string mask)
            {
                var made = Card("/Soft gs q 96 0 0 56 -3 -3 cm /Photo Do Q", "/ExtGState << /Soft << /SMask << /S /Luminosity /G 5 0 R >> >> >> " +
                                                                            "/XObject << /Photo 6 0 R >>");
                made.Stream("/Subtype /Form /BBox [-9 -9 99 59] /Group << /S /Transparency /CS /DeviceGray >>", mask);
                made.Stream("/Subtype /Image /ColorSpace /DeviceGray /Width 384 /Height 224 /BitsPerComponent 8 ", Dots());
                return made;
            }
            Assert.Equal("ends left from 0 to 50 mm, 0.3 mm before it", Cut(Pictured("1 g" + Whole)));
            Assert.Equal("", Cut(Pictured("0 g" + Whole)));
        }
    }
}
