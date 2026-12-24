using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace CorelMcp.Host
{
    /// <summary>
    /// A look through a file. It ends when it takes longer than anybody waits for or more memory than there is to spare, as one
    /// that was made to harm could, and when the call it is for is taken back: whoever looks asks now and then whether to go on,
    /// and one that forgot to ask is ended from outside.
    /// </summary>
    internal sealed class Looking
    {
        /// <summary>How long one may take, when nobody says less.</summary>
        private static readonly TimeSpan Usual = TimeSpan.FromMinutes(2);

        /// <summary>How much memory one may take. With each eighth of that from there on what is left over in it is cleared again.</summary>
        internal const long Most = 1L << 30;

        /// <summary>So many small steps are taken between two looks at the clock, and no piece of memory this small is asked for.</summary>
        private const int Steps = 256, Little = 1 << 16;

        /// <summary>
        /// From outside it is looked after so often, ms; one that is over has so long to say so itself. It has room for more
        /// calls in calls than any file's lists and drawings in each other come to.
        /// </summary>
        private const int Often = 100, Patience = 300, Deep = 16 << 20;

        private sealed class Call
        {
            public volatile bool Over;
        }

        private static volatile Call _now = new Call();

        private readonly Stopwatch _since = Stopwatch.StartNew();
        private readonly long _most, _before = GC.GetTotalMemory(false);
        private readonly Call _call;
        private long _clear;
        private int _taken;

        /// <summary>How long this one may take.</summary>
        public TimeSpan Longest { get; }

        public Looking(TimeSpan? longest = null, long most = Most) : this(new Call(), longest ?? Usual, most) { }

        private Looking(Call call, TimeSpan longest, long most)
        {
            _call = call;
            Longest = longest;
            _clear = _most = most;
        }

        /// <summary>One for the call that runs now, which takes no longer than a call may.</summary>
        public static Looking ForThisCall()
        {
            var most = HostContext.Settings?.Timeout ?? Usual;
            return new Looking(_now, most < Usual ? most : Usual, Most);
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

        /// <summary>
        /// A look on a thread of its own. When it is over and goes on all the same, that is ended: there are more ways to be kept
        /// busy by a file than places that ask.
        /// </summary>
        public T Do<T>(Func<T> look)
        {
            var found = default(T);
            ExceptionDispatchInfo wrong = null;
            var thread = new Thread(() =>
            {
                try { found = look(); }
                catch (ThreadAbortException) { Thread.ResetAbort(); }
                catch (Exception ex) { wrong = ExceptionDispatchInfo.Capture(ex); }
            }, Deep) { IsBackground = true, Name = "CorelMcp.Look" };
            thread.Start();
            while (!thread.Join(Often))
                try
                {
                    Ask(-_most / 4);
                }
                catch (Exception ex)
                {
                    if (thread.Join(Patience)) break; // it says itself how it ended
                    Log.Warn("A look through a file is ended from outside: " + ex.Message);
                    thread.Abort();
                    thread.Join(Patience);
                    throw;
                }
            wrong?.Throw();
            return found;
        }

        /// <summary>Asked before every step, or before so many: throws when it is over.</summary>
        public void GoOn(int steps = 1)
        {
            if ((_taken += steps) < Steps) return;
            _taken = 0;
            Ask(0);
        }

        /// <summary>Asked before so many bytes are taken in one piece: throws when there is no room for them.</summary>
        public void Room(long bytes)
        {
            if (bytes >= Little) Ask(bytes);
        }

        /// <summary>
        /// One more in a list that may grow long, of things that take so many bytes each. When it is full it is laid anew, twice
        /// as large, beside what there is of it: that is asked for.
        /// </summary>
        public void Put<T>(List<T> list, T one, int bytes)
        {
            if (list.Count == list.Capacity) Room(2L * bytes * list.Count);
            list.Add(one);
        }

        private void Ask(long more)
        {
            if (_call.Over) throw new OperationCanceledException("the call was taken back");
            if (_since.Elapsed > Longest)
                throw new InvalidDataException("it takes longer than " + Longest.TotalSeconds + " s to be looked through");
            if (GC.GetTotalMemory(false) - _before + more <= _clear) return;
            GC.Collect();
            var taken = GC.GetTotalMemory(false) - _before + more;
            if (taken > _most) throw new InvalidDataException("there is more in it than can be looked at");
            _clear = Math.Max(_most, taken + _most / 8);
        }
    }
}
