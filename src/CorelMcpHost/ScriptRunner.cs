using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Corel;
using CorelMcp.Json;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// Runs the code of <c>run_code</c> on the bridge's thread: one undo step, the screen still until it ends, and
    /// stopped at its time limit or when the client takes the call back.
    /// </summary>
    internal static class ScriptRunner
    {
        private static Running _running;

        /// <summary>How long code that is stopped may take to come to its next statement, before its thread is aborted.</summary>
        private static readonly TimeSpan Grace = TimeSpan.FromSeconds(1);

        /// <summary>The same as the server ends: Claude Code leaves it half a second, for the screen and the undo step too.</summary>
        private static readonly TimeSpan LastGrace = TimeSpan.FromMilliseconds(100);

        /// <summary>
        /// Stop the code that runs now, or is about to: the client no longer waits for it, or is gone altogether.
        /// </summary>
        public static void Cancel(bool atTheEnd = false)
        {
            var running = Volatile.Read(ref _running);
            if (running != null) running.Stop("stopped: the call was taken back", atTheEnd ? LastGrace : Grace);
        }

        public static JsonValue Run(string code, TimeSpan limit)
        {
            var running = new Running(limit);
            Volatile.Write(ref _running, running);
            try
            {
                var method = ScriptCompiler.Compile(code); // here: CorelDRAW isn't held up meanwhile
                return CorelBridge.Run<JsonValue>(() => Execute(method, running));
            }
            finally
            {
                Volatile.Write(ref _running, null);
            }
        }

        private static JsonValue Execute(Func<ScriptScope, object> method, Running running)
        {
            using (AtWork.In(HostContext.Connection.Pid)) return InOneStep(method, running);
        }

        private static JsonValue InOneStep(Func<ScriptScope, object> method, Running running)
        {
            var app = CorelBridge.Application;
            var doc = app.ActiveDocument;
            var scope = new ScriptScope(app, running.Step);
            var watch = Stopwatch.StartNew();
            var before = app.Optimization;
            var grouped = false;
            var result = new JsonObject();
            try
            {
                app.Optimization = true;
                if (doc != null)
                {
                    doc.BeginCommandGroup("Claude");
                    grouped = true;
                }
                result["result"] = running.Do(() => ScriptValue.ToJson(method(scope)));
            }
            catch (Exception ex) when (!HostContext.Connection.IsLost(ex))
            {
                throw new ToolArgumentException(Failure(ex, scope));
            }
            finally
            {
                if (grouped) Quietly(() => doc.EndCommandGroup());
                Quietly(() => app.Optimization = before);
                if (!before) Quietly(() => app.Refresh());
            }
            if (scope.Printed.Length > 0) result["printed"] = scope.Printed;
            result["ms"] = watch.ElapsedMilliseconds;
            return result;
        }

        /// <summary>The document the code began in may be closed by now, or CorelDRAW gone.</summary>
        private static void Quietly(Action action)
        {
            try { action(); }
            catch (COMException ex) { Log.Warn("run_code: " + ex.Message); }
            catch (InvalidComObjectException ex) { Log.Warn("run_code: " + ex.Message); }
        }

        /// <summary>What Windows says of a class it doesn't know, as it knows none of CorelDRAW's.</summary>
        private const int NoSuchClass = unchecked((int)0x80040154);

        /// <summary>What went wrong and at which line of the code, with what it had printed.</summary>
        private static string Failure(Exception ex, ScriptScope scope)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            var text = scope.Line == 0 ? "" : "line " + scope.Line + ": ";
            text += ex is ScriptStopped ? ex.Message : ex.GetType().Name + ": " + ex.Message;
            var com = ex as COMException;
            if (com != null) text += " (0x" + com.ErrorCode.ToString("X8") + ")";
            if (com?.ErrorCode == NoSuchClass)
                text += "\nCorelDRAW's objects aren't made with 'new' from outside it: app makes them, or the object they belong to " +
                        "(search_api 'Create').";
            text += "\nWhat ran before it stays in the document, as one step (undo).";
            if (scope.Printed.Length > 0) text += "\nPrinted until then:\n" + scope.Printed;
            return text;
        }

        /// <summary>The code was stopped from outside.</summary>
        private sealed class ScriptStopped : Exception
        {
            public ScriptStopped(string why) : base(why) { }
        }

        /// <summary>
        /// One run of code, which another thread can stop: at its next statement; where it comes to none (it waits, or
        /// runs in somebody else's loop) its thread is aborted a moment later. The abort ends here, never outside.
        /// </summary>
        private sealed class Running
        {
            private const int Open = 0;
            private const int Done = 1;
            private const int Aborting = 2;

            private readonly TimeSpan _limit;
            private Thread _thread;
            private int _state;
            private volatile string _why;

            public Running(TimeSpan limit)
            {
                _limit = limit;
            }

            /// <summary>Between two statements: here the code stops, if it is to stop.</summary>
            public void Step()
            {
                if (_why != null) throw new ScriptStopped(_why);
            }

            public T Do<T>(Func<T> work)
            {
                Step();
                _thread = Thread.CurrentThread;
                using (new Timer(_ => Stop("stopped: it ran longer than " + _limit.TotalSeconds + " s", Grace), null, _limit,
                    Timeout.InfiniteTimeSpan))
                {
                    try
                    {
                        var result = default(T);
                        ExceptionDispatchInfo failure = null;
                        try
                        {
                            result = work();
                        }
                        catch (Exception ex) when (!(ex is ThreadAbortException))
                        {
                            failure = ExceptionDispatchInfo.Capture(ex);
                        }
                        // Either no abort can come any more, or one is under way: then it is awaited here.
                        if (Interlocked.CompareExchange(ref _state, Done, Open) == Aborting)
                            Thread.Sleep(Timeout.Infinite);
                        if (failure != null) failure.Throw();
                        return result;
                    }
                    catch (ThreadAbortException)
                    {
                        Thread.ResetAbort();
                        throw new ScriptStopped(_why);
                    }
                }
            }

            /// <summary>Asked twice, it is stopped by whichever has the shorter patience, for the reason given first.</summary>
            public void Stop(string why, TimeSpan grace)
            {
                if (_why == null) _why = why;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(grace);
                    if (_thread != null && Interlocked.CompareExchange(ref _state, Aborting, Open) == Open)
                        _thread.Abort();
                });
            }
        }
    }
}
