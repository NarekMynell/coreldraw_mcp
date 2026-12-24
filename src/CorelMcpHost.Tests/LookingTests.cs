using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using CorelMcp;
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

        [Fact]
        public void It_takes_no_longer_than_a_call_may()
        {
            var usual = HostContext.Settings;
            try
            {
                foreach (var (most, told) in new[] { (0.0, "0"), (86400, "120") })
                {
                    HostContext.Settings = new HostSettings { Timeout = TimeSpan.FromSeconds(most) };
                    var looking = Looking.ForThisCall();
                    if (most == 0) Assert.Equal("it takes longer than 0 s to be looked through", Assert.Throws<InvalidDataException>(() => Look(looking)).Message);
                    else Look(looking);
                    Assert.Equal(told, looking.Longest.TotalSeconds.ToString());
                }
            }
            finally
            {
                HostContext.Settings = usual;
            }
        }

        [Fact]
        public void What_is_found_or_goes_wrong_on_its_own_thread_comes_back()
        {
            var here = Thread.CurrentThread.ManagedThreadId;
            Assert.NotEqual(here, new Looking().Do(() => Thread.CurrentThread.ManagedThreadId));
            Assert.Equal("of its own", Assert.Throws<InvalidDataException>(
                () => new Looking().Do<int>(() => throw new InvalidDataException("of its own"))).Message);
            // One that is over and says so itself is let: it knows best what it was.
            Assert.Equal("of its own", Assert.Throws<IOException>(() => new Looking(TimeSpan.Zero).Do<int>(() =>
            {
                Thread.Sleep(200);
                throw new IOException("of its own");
            })).Message);
            // Lists in lists, forms in forms: deeper than a thread has room for as a rule.
            int Deep(int left) => left == 0 ? 0 : 1 + Deep(left - 1);
            Assert.Equal(60000, new Looking().Do(() => Deep(60000)));
        }

        [Fact]
        public void One_that_forgets_to_ask_is_ended_from_outside()
        {
            var ended = 0;
            int Forgetful()
            {
                try { while (true) Thread.SpinWait(100); }
                finally { Interlocked.Increment(ref ended); }
            }
            Assert.Equal("it takes longer than 0.2 s to be looked through",
                Assert.Throws<InvalidDataException>(() => new Looking(TimeSpan.FromSeconds(0.2)).Do(Forgetful)).Message);
            Assert.Equal(1, ended);

            Looking.Begin();
            var looking = Looking.ForThisCall();
            using (new Timer(_ => Looking.TakeBack(), null, 300, Timeout.Infinite))
                Assert.Throws<OperationCanceledException>(() => looking.Do(Forgetful));
            Looking.Begin();
            Assert.Equal(2, ended);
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
        public void It_ends_before_what_there_is_no_room_for_is_taken()
        {
            var looking = Room(64);
            for (var i = 0; i < 9; i++) looking.Room(40 << 20); // asked for, and not kept
            Assert.Equal(TooMuch, Assert.Throws<InvalidDataException>(() => looking.Room(80 << 20)).Message);
            new Looking(TimeSpan.Zero).Room(4096); // for a little nobody looks at the clock
            Assert.Throws<InvalidDataException>(() => new Looking(TimeSpan.Zero).Room(1 << 20));
        }

        [Fact]
        public void A_list_grows_only_while_there_is_room_for_one_twice_as_long()
        {
            var list = new List<long>();
            var looking = Room(64);
            Assert.Equal(TooMuch, Assert.Throws<InvalidDataException>(() =>
            {
                for (var i = 0; i < 9 << 20; i++) looking.Put(list, i, 8);
            }).Message);
            Assert.Equal(1 << 22, list.Count); // 32 MB of them, and 64 more would come beside these
        }

        [Fact]
        public void A_DXF_is_read_only_when_there_is_room_for_its_letters()
        {
            var path = Written(Card(Blue)); // a place for a file, no more
            System.IO.File.WriteAllText(path, "0\nSECTION\n2\nHEADER\n999\n" + new string('x', 10 << 20) + "\n0\nENDSEC\n0\nEOF\n");
            Assert.Equal(TooMuch, Assert.Throws<InvalidDataException>(() => DxfCheck.Of(path, new DxfPlan(), Room(24))).Message);
            Assert.False(DxfCheck.Of(path, new DxfPlan(), Room(64))["clean"].Value<bool>()); // there is nothing to cut in it
        }

        [Fact]
        public void One_that_forgets_to_ask_is_ended_from_outside_once_it_has_a_quarter_more()
        {
            var kept = new List<byte[]>();
            Assert.Equal(TooMuch, Assert.Throws<InvalidDataException>(() => Room(64).Do<int>(() =>
            {
                while (true)
                {
                    if (kept.Count < 400) kept.Add(new byte[1 << 20]);
                    Thread.Sleep(2);
                }
            })).Message);
            Assert.InRange(kept.Count, 75, 399);
            kept.Clear();
            // With less than that it goes on: it asks itself when it takes more.
            Assert.Equal(7, Room(64).Do(() =>
            {
                for (var i = 0; i < 70; i++) kept.Add(new byte[1 << 20]);
                Thread.Sleep(900);
                return 7;
            }));
        }

        [Fact]
        public void No_part_is_unpacked_that_there_is_no_room_for()
        {
            // A drawing, what tells of the file, a picture's squares, a table of contents: 30 to 100 MB each, of some 100 KB.
            byte[] zeros = PdfMade.Deflated(new byte[30 << 20]), packed = PdfMade.Deflated(PdfMade.Latin(new string('z', 9 << 20)));
            var told = Card(Blue);
            told.Change(1, "<< /Type /Catalog /Pages 2 0 R /Metadata 5 0 R >>");
            told.Stream("/Filter /FlateDecode", zeros);
            var photo = Card("90 0 0 50 0 0 cm /I Do", "/XObject << /I 5 0 R >>");
            var head = new byte[] { 0xff, 0xd8, 0xff, 0xc2, 0, 17, 8, 0x20, 0, 0x20, 0, 3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0 };
            photo.Stream("/Subtype /Image /Width 8192 /Height 8192 /BitsPerComponent 8 /ColorSpace /DeviceRGB /Filter /DCTDecode", head.Concat(new byte[400000]).ToArray());
            foreach (var (what, made) in new[]
                     {
                         ("drawing", Drawn("/Filter /FlateDecode", zeros)), ("eighty-fives", Drawn("/Filter [/FlateDecode /ASCII85Decode]", packed)),
                         ("metadata", told), ("picture", photo)
                     })
            {
                var bytes = made.Bytes();
                Assert.Equal((what, TooMuch), (what, Assert.Throws<InvalidDataException>(() => Look(bytes, null, Room(24))).Message));
                Assert.Equal((what, 1), (what, Look(bytes)["pages"].Value<int>()));
            }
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
