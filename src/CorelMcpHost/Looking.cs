using System;
using System.Diagnostics;
using System.IO;

namespace CorelMcp.Host
{
    /// <summary>
    /// A look through a file. It ends when it takes longer than anybody waits for or more memory than there is to spare, as one
    /// that was made to harm could, and when the call it is for is taken back: whoever looks asks now and then whether to go on.
    /// </summary>
    internal sealed class Looking
    {
        /// <summary>How long one may take.</summary>
        internal static readonly TimeSpan Longest = TimeSpan.FromMinutes(2);

        /// <summary>How much memory one may take. With each eighth of that from there on what is left over in it is cleared again.</summary>
        internal const long Most = 1L << 30;

        /// <summary>So many small steps are taken between two looks at the clock.</summary>
        private const int Steps = 256;

        private sealed class Call
        {
            public volatile bool Over;
        }

        private static volatile Call _now = new Call();

        private readonly Stopwatch _since = Stopwatch.StartNew();
        private readonly TimeSpan _longest;
        private readonly long _most, _before = GC.GetTotalMemory(false);
        private readonly Call _call;
        private long _clear;
        private int _taken;

        public Looking(TimeSpan? longest = null, long most = Most) : this(new Call(), longest ?? Longest, most) { }

        private Looking(Call call, TimeSpan longest, long most)
        {
            _call = call;
            _longest = longest;
            _clear = _most = most;
        }

        /// <summary>One for the call that runs now.</summary>
        public static Looking ForThisCall()
        {
            return new Looking(_now, Longest, Most);
        }

        /// <summary>Another call runs from now on.</summary>
        public static void Begin()
        {
            _now = new Call();
        }

        /// <summary>The call that runs now is taken back: nobody waits for what is found.</summary>
        public static void TakeBack()
        {
            _now.Over = true;
        }

        /// <summary>Asked before every step, or before so many: throws when it is over.</summary>
        public void GoOn(int steps = 1)
        {
            if ((_taken += steps) < Steps) return;
            _taken = 0;
            if (_call.Over) throw new OperationCanceledException("the call was taken back");
            if (_since.Elapsed > _longest)
                throw new InvalidDataException("it takes longer than " + _longest.TotalSeconds + " s to be looked through");
            if (GC.GetTotalMemory(false) - _before <= _clear) return;
            var taken = GC.GetTotalMemory(true) - _before;
            if (taken > _most) throw new InvalidDataException("there is more in it than can be looked at");
            _clear = Math.Max(_most, taken + _most / 8);
        }
    }
}
