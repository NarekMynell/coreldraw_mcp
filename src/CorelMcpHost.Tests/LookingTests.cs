using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CorelMcp.Host;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>A look through a file ends when nobody waits for it any longer.</summary>
    [Collection("corel thread")] // which call runs now is one for the whole process
    public sealed class LookingTests
    {
        private static void Look(Looking looking)
        {
            for (var i = 0; i < 1000; i++) looking.GoOn();
        }

        [Fact]
        public void It_ends_when_it_takes_too_long()
        {
            Look(new Looking());
            Assert.Equal("it takes longer than 0 s to be looked through",
                Assert.Throws<InvalidDataException>(() => Look(new Looking(TimeSpan.Zero))).Message);
            Assert.Throws<InvalidDataException>(() => new Looking(TimeSpan.Zero).GoOn(5000)); // one step as long as many
        }

        [Fact]
        public void It_ends_with_the_call_it_is_for_and_no_other()
        {
            Looking.Begin();
            Looking calls = Looking.ForThisCall(), nobodys = new Looking();
            Look(calls);
            Looking.TakeBack();
            Assert.Throws<OperationCanceledException>(() => Look(calls));
            Assert.Throws<OperationCanceledException>(() => Look(Looking.ForThisCall())); // one that only begins now
            Look(nobodys);
            Looking.Begin();
            Look(Looking.ForThisCall());
        }
    }

    /// <summary>Nothing else runs beside these tests: the memory they look at is all of the process's.</summary>
    [CollectionDefinition("alone", DisableParallelization = true)]
    public sealed class Alone { }

    /// <summary>However much a small file unpacks to, a look through it takes no more memory than there is to spare.</summary>
    [Collection("alone")]
    public sealed class LookingRoomTests : PdfTests
    {
        private const string TooMuch = "there is more in it than can be looked at";

        /// <summary>A look that may take so many MB, once what others have left over is cleared away.</summary>
        private static Looking Room(int most)
        {
            GC.Collect();
            return new Looking(most: (long)most << 20);
        }

        [Fact]
        public void It_ends_when_it_takes_too_much_memory()
        {
            var kept = new List<byte[]>();
            var looking = Room(64);
            Assert.Equal(TooMuch, Assert.Throws<InvalidDataException>(() =>
            {
                for (var i = 0; i < 200; i++)
                {
                    kept.Add(new byte[1 << 20]);
                    looking.GoOn(256);
                }
            }).Message);
            Assert.InRange(kept.Count, 60, 73); // it looks again with each eighth
        }

        [Fact]
        public void What_is_over_and_done_with_takes_none()
        {
            var last = new byte[0];
            var looking = Room(64);
            for (var i = 0; i < 2000; i++)
            {
                last = new byte[1 << 20];
                looking.GoOn(256);
            }
            Assert.Equal(1 << 20, last.Length);
        }

        private static string Many(int count, Func<int, string> one)
        {
            return string.Concat(Enumerable.Range(0, count).Select(one));
        }

        [Theory]
        // so much of it in one thing that is painted, each of these a few bytes in the file
        [InlineData("rectangles", " f")]
        [InlineData("bends", " f")]
        [InlineData("corners", " 1 j 5 w S")]
        [InlineData("dots", " 1 J 5 w S")]
        [InlineData("frames", " W n -3 -3 96 56 re f")]
        public void A_small_file_that_takes_much_of_it_is_refused(string what, string painted)
        {
            const int many = 150000;
            string At(int i) => i % 90 + "." + i % 7 + " " + i % 50 + "." + i % 9;
            var drawing = what == "bends" ? "0 0 m " + Many(many, i => At(i) + " " + At(3 * i) + " " + At(7 * i) + " c ")
                : what == "corners" ? "0 0 m " + Many(many, i => At(11 * i) + " l ")
                : what == "dots" ? Many(many, i => At(i) + " m " + At(i) + " l ") : Many(many, i => At(i) + " 1 1 re ");
            var made = Card(Blue + "0 0 0 1 k " + drawing + painted).Bytes();
            Assert.Equal((what, TooMuch), (what, Assert.Throws<InvalidDataException>(() => Look(made, null, Room(16))).Message));
            Assert.Equal((what, 1), (what, Look(made)["pages"].Value<int>())); // there is room for that much as a rule
        }

        [Fact]
        public void Much_that_comes_one_after_another_is_looked_at_however_much_it_is()
        {
            // Each is over before the next one comes.
            var drawing = Many(60000, i => "0 0 0 1 k " + (2 + i % 80) + " " + (2 + i % 40) + " 1 1 re f " + (2 + i % 80) + " 9 m " + (2 + i % 70) + " 20 l S ");
            Assert.Equal("", All(Look(Card(Blue + drawing).Bytes(), null, Room(96))));
        }
    }
}
