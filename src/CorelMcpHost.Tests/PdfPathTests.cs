using System;
using System.Collections.Generic;
using System.Linq;
using CorelMcp.Host;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What a pen leaves along a line, at its corners and at its ends, and what of an outline is a rectangle.</summary>
    public sealed class PdfPathTests
    {
        /// <summary>An outline in a few words, as a page has them: m, l, c, h; the places in points.</summary>
        private static PdfPath Drawn(string said)
        {
            var path = new PdfPath(new Looking());
            var at = new List<Spot>();
            var numbers = new List<double>();
            foreach (var word in said.Split(' '))
            {
                if (double.TryParse(word, out var number))
                {
                    numbers.Add(number);
                    continue;
                }
                at = Enumerable.Range(0, numbers.Count / 2).Select(i => new Spot(numbers[2 * i], numbers[2 * i + 1])).ToList();
                numbers.Clear();
                if (word == "m") path.Begin(at[0]);
                if (word == "l") path.To(at[0]);
                if (word == "c") path.Bend(at[0], at[1], at[2]);
                if (word == "h") path.Close();
            }
            path.End();
            return path;
        }

        /// <summary>Whether a place lies in one of the strips a pen leaves, which all run the same way round.</summary>
        private static bool Covers(PdfPath path, PdfPen pen, double x, double y)
        {
            bool IsIn(PdfContour contour)
            {
                var strip = contour.Spots;
                var round = 0;
                for (int i = 0, j = strip.Length - 1; i < strip.Length; j = i++)
                {
                    double aside = (strip[i].X - strip[j].X) * (y - strip[j].Y) - (strip[i].Y - strip[j].Y) * (x - strip[j].X);
                    if (strip[j].Y <= y && strip[i].Y > y && aside > 0) round++;
                    if (strip[j].Y > y && strip[i].Y <= y && aside < 0) round--;
                }
                Assert.InRange(round, -1, 0); // the other way round it would take away from its neighbours
                return round != 0;
            }
            return path.Strips(pen).Any(IsIn);
        }

        private const string Corner = "0 0 m 10 0 l 10 10 l"; // turning left at 10,0
        private const string Other = "0 0 m 10 0 l 10 -10 l"; // and right
        private const string Square = "0 0 m 10 0 l 10 10 l 0 10 l h";

        [Theory]
        // a line 2 wide: how its corner is filled, and how far
        [InlineData(Corner, 0, 0, 10, 10.9, -0.9, true)]
        [InlineData(Corner, 0, 0, 10, 11.1, -0.5, false)]
        [InlineData(Corner, 0, 0, 1.42, 10.9, -0.9, true)] // the tip is 1.414 times as long as the line is wide
        [InlineData(Corner, 0, 0, 1.41, 10.6, -0.6, false)]
        [InlineData(Corner, 0, 0, 1.41, 10.4, -0.4, true)]
        [InlineData(Corner, 0, 2, 10, 10.4, -0.4, true)]
        [InlineData(Corner, 0, 2, 10, 10.6, -0.6, false)]
        [InlineData(Corner, 0, 1, 10, 10.6, -0.6, true)]
        [InlineData(Corner, 0, 1, 10, 10.8, -0.8, false)]
        [InlineData(Other, 0, 0, 10, 10.9, 0.9, true)]
        [InlineData(Other, 0, 2, 10, 10.4, 0.4, true)]
        [InlineData(Other, 0, 2, 10, 10.6, 0.6, false)]
        [InlineData(Other, 0, 1, 10, 10.6, 0.6, true)]
        // a sharp one, and one that turns back
        [InlineData("0 0 m 10 0 l 0 1 l", 0, 0, 30, 15, -0.25, true)] // nearly 20 times as long
        [InlineData("0 0 m 10 0 l 0 1 l", 0, 0, 10, 12, -0.1, false)]
        [InlineData("0 0 m 10 0 l 0 0 l", 0, 1, 10, 10.9, 0, true)]
        [InlineData("0 0 m 10 0 l 0 0 l", 0, 0, 10, 10.1, 0, false)]
        // where a contour began it is a corner only when it was closed
        [InlineData(Square, 0, 0, 10, -0.9, -0.9, true)]
        [InlineData(Square, 0, 2, 10, -0.6, -0.6, false)]
        [InlineData("0 0 m 10 0 l 10 10 l 0 10 l 0 0 l", 0, 0, 10, -0.1, -0.1, false)]
        [InlineData("0 0 m 10 0 l 10 10 l 0 10 l 0 0 l h", 0, 0, 10, -0.9, -0.9, true)]
        [InlineData(Square + " 20 20 l", 0, 0, 10, 20.9, 20.9, false)] // what is drawn on is another line, from 0,0
        [InlineData(Square + " 20 20 l", 0, 0, 10, 15, 15, true)]
        // its ends: cut off, round, longer by half its width
        [InlineData(Corner, 0, 0, 10, -0.1, 0, false)]
        [InlineData(Corner, 1, 0, 10, -0.95, 0, true)]
        [InlineData(Corner, 1, 0, 10, -0.65, 0.65, true)]
        [InlineData(Corner, 1, 0, 10, -0.65, -0.65, true)]
        [InlineData(Corner, 1, 0, 10, -0.8, -0.8, false)]
        [InlineData(Corner, 2, 0, 10, -0.9, -0.9, true)]
        [InlineData(Corner, 2, 0, 10, -1.1, 0, false)]
        [InlineData(Corner, 0, 0, 10, 10, 10.1, false)]
        [InlineData(Corner, 1, 0, 10, 9.35, 10.65, true)]
        [InlineData(Corner, 1, 0, 10, 10.65, 10.65, true)]
        [InlineData(Corner, 2, 0, 10, 10.9, 10.9, true)]
        [InlineData(Square, 2, 2, 10, -0.9, -0.9, false)] // a closed one has none
        // a line of one place is a dot, for a round pen alone
        [InlineData("5 5 m 5 5 l", 1, 0, 10, 5.95, 5, true)]
        [InlineData("5 5 m 5 5 l", 1, 0, 10, 4.35, 4.35, true)]
        [InlineData("5 5 m 5 5 l", 1, 0, 10, 5.8, 5.8, false)]
        [InlineData("5 5 m 5 5 l", 0, 0, 10, 5, 5, false)]
        [InlineData("5 5 m 5 5 l", 2, 0, 10, 5, 5, false)]
        [InlineData("5 5 m 5 5 5 5 5 5 c h", 1, 0, 10, 5, 5.95, true)]
        [InlineData("5 5 m", 1, 0, 10, 5, 5, false)] // where nothing was drawn there is none
        // a place that is said twice is no corner
        [InlineData("0 0 m 10 0 l 10 0 l 20 0 l", 0, 0, 10, 10, 0.9, true)]
        [InlineData("0 0 m 0 0 l 10 0 l", 2, 0, 10, -0.9, 0.9, true)]
        public void A_pen_leaves_what_it_is_told_to(string said, int cap, int join, double limit, double x, double y, bool covered)
        {
            Assert.Equal(covered, Covers(Drawn(said), new PdfPen { Width = 2, Cap = cap, Join = join, Limit = limit }, x, y));
        }

        [Fact]
        public void Where_a_bend_goes_on_a_line_is_round_whatever_its_corners_are()
        {
            // Half a circle of 1 with a line 8 wide: all that is as near to it as half of that is covered, but behind its ends.
            var bow = Drawn("-1 0 m -1 1.3333 1 1.3333 1 0 c");
            foreach (var join in new[] { 0, 1, 2 })
                for (var angle = 5; angle < 180; angle += 5)
                {
                    double x = Math.Cos(angle * Math.PI / 180), y = Math.Sin(angle * Math.PI / 180);
                    Assert.True(Covers(bow, new PdfPen { Width = 8, Join = join, Limit = 10 }, 4.9 * x, 4.9 * y));
                    Assert.False(Covers(bow, new PdfPen { Width = 8, Join = join, Limit = 10 }, 5.2 * x, 5.2 * y));
                }
            // Where it meets a line there is a corner, as its handles say, not its first small piece.
            const string met = "0 0 m 10 0 l 10 5 15 10 20 10 c";
            Assert.True(Covers(Drawn(met), new PdfPen { Width = 2, Limit = 1.42 }, 10.9, -0.9));
            Assert.False(Covers(Drawn(met), new PdfPen { Width = 2, Limit = 1.41 }, 10.9, -0.9));
            Assert.False(Covers(Drawn(met), new PdfPen { Width = 2, Join = 2, Limit = 10 }, 10.6, -0.6));
            // Handles that lie where it begins or ends say nothing: the next one does.
            foreach (var bend in new[] { "10 0 15 10 20 10 c", "10 5 20 10 20 10 c", "10 0 20 10 20 10 c" })
                Assert.True(Covers(Drawn("0 0 m 10 0 l " + bend), new PdfPen { Width = 2, Cap = 2, Limit = 10 }, 20.6, bend.Contains("15") ? 10.9 : 10.6));
        }

        [Fact]
        public void The_box_round_a_line_is_as_large_as_what_the_pen_leaves()
        {
            string Boxes(string said, PdfPen pen)
            {
                var boxes = new List<Box>();
                Drawn(said).Strips(pen, boxes);
                return string.Join("; ", boxes.Select(box => FormattableString.Invariant($"{box.X0:0.#} {box.Y0:0.#} {box.X1:0.#} {box.Y1:0.#}")));
            }
            Assert.Equal("0 -1 11 10", Boxes(Corner, new PdfPen { Width = 2, Limit = 10 }));
            Assert.Equal("-1 -1 11 11", Boxes(Corner, new PdfPen { Width = 2, Cap = 2, Limit = 10 }));
            const string dotted = Square + " 30 30 m 30 30 l"; // a dot has one only where the pen leaves it
            Assert.Equal("-1 -1 11 11", Boxes(dotted, new PdfPen { Width = 2, Limit = 10 }));
            Assert.Equal("-1 -1 11 11; 29 29 31 31", Boxes(dotted, new PdfPen { Width = 2, Cap = 1, Limit = 10 }));
        }

        [Theory]
        [InlineData("3 0 7 0 10 0 c", false)]
        [InlineData("0 0 10 0 10 0 c", false)]
        [InlineData("9 0 1 0 10 0 c", false)]
        [InlineData("3 0.04 7 -0.04 10 0 c", false)]
        [InlineData("3 1 7 0 10 0 c", true)]
        [InlineData("3 0 7 1 10 0 c", true)]
        [InlineData("-3 0 7 0 10 0 c", true)] // out behind where it begins, and back
        [InlineData("3 0 13 0 10 0 c", true)]
        [InlineData("3 0 7 0 0 0 c", true)]
        public void A_bend_with_its_handles_on_the_way_is_a_straight_line(string said, bool isBent)
        {
            var contour = Drawn("0 0 m " + said + " 10 10 l h").Contours().Single();
            Assert.Equal(isBent, contour.Bent != null);
            if (!isBent) Assert.Equal(4, contour.Spots.Length); // where it begins, its two corners, and there again
        }

        [Fact]
        public void One_of_many_contours_is_gone_through_no_longer_than_there_is_time()
        {
            var path = new PdfPath(new Looking(TimeSpan.Zero));
            for (var i = 0; i < 300; i++) path.Add(new Spot(i, 0), new Spot(i, 1), new Spot(i + 1, 1));
            Assert.Throws<System.IO.InvalidDataException>(() => path.Contours());
        }

        [Theory]
        [InlineData("0 0 m 10 0 l 10 5 l 0 5 l h", true)]
        [InlineData("0 0 m 0 5 l 10 5 l 10 0 l h", true)]
        [InlineData("0 0 m 10 0 l 10 5 l 0 5 l", true)] // left open it is closed all the same
        [InlineData("0 0 m 10 0 l 10 5 l 1 5 l h", false)]
        [InlineData("0 0 m 10 1 l 9 6 l -1 5 l h", false)] // turned
        [InlineData("5 0 m 10 5 l 5 10 l 0 5 l h", false)]
        [InlineData("0 0 m 10 0 l 10 5 l h", false)]
        [InlineData("0 0 m 10 0 l 10 5 l 0 5 l 0 2 l h", false)]
        [InlineData("0 0 m 10 0 10 0 10 5 c 0 5 l h", false)]
        [InlineData("0 0 m 10 0 l 10 5 l 0 5 l h 2 2 m 3 2 l 3 3 l 2 3 l h", false)] // one in another
        [InlineData("0 0 m 10 0 l 0 5 l 10 5 l h", false)] // across
        public void A_rectangle_that_lies_straight_is_known(string said, bool isBox)
        {
            Assert.Equal(isBox, Drawn(said).IsBox);
        }
    }
}
