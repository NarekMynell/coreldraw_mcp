using System;
using System.IO;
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
}
