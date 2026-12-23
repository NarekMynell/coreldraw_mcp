using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Corel;
using CorelMcp.Tools;
using corel = Corel.Interop.VGCore;

namespace CorelMcp.Host
{
    /// <summary>
    /// The CorelDRAW the server works in, reached from outside through COM: the one open on this desktop, else one it
    /// starts. Attached at the first call that needs it, and again after it was closed. Everything here but
    /// <see cref="Pid"/> and <see cref="Started"/> runs on the bridge's thread.
    /// </summary>
    internal sealed class CorelConnection
    {
        /// <summary>How long a CorelDRAW may take to start; the first start of a day is slow on an old PC.</summary>
        internal static TimeSpan StartPatience = TimeSpan.FromSeconds(120);

        /// <summary>What a call to a program that is gone fails with.</summary>
        private static readonly HashSet<int> Gone = new HashSet<int>
        {
            unchecked((int)0x800706BA), // the RPC server is unavailable
            unchecked((int)0x800706BE), // the remote procedure call failed
            unchecked((int)0x80010108), // the object invoked has disconnected from its clients
            unchecked((int)0x80010007), // the callee is not available and disappeared
            unchecked((int)0x80010012)  // the callee is not available and disappeared, the call did not execute
        };

        private static readonly HashSet<int> Busy = new HashSet<int>
        {
            unchecked((int)0x80010001), // call was rejected by callee
            unchecked((int)0x8001010A)  // the message filter indicated that the application is busy
        };

        /// <summary>The program's process name.</summary>
        internal const string Program = "CorelDRW";

        private readonly HostSettings _settings;
        private readonly HashSet<int> _adopted = new HashSet<int>();
        private volatile string _abandoned;
        private corel.Application _app;
        private Process _process;
        private volatile int _pid;
        private volatile bool _started;

        public CorelConnection(HostSettings settings)
        {
            _settings = settings;
        }

        /// <summary>The CorelDRAW's process; 0 while there is none.</summary>
        public int Pid { get { return _pid; } }

        /// <summary>Whether this server started it: then nobody else works in it.</summary>
        public bool Started { get { return _started; } }

        /// <summary>Before each call: attached to a CorelDRAW that runs, with its document in millimetres.</summary>
        private void Ensure()
        {
            if (_app != null && !Runs())
            {
                Drop();
                Notes.Add("CorelDRAW was closed or ended since the last call; what was not saved is lost.");
            }
            if (_app == null) Connect();
            WorkingUnit.Apply(_app);
        }

        private bool Runs()
        {
            try { return _process == null || !_process.HasExited; }
            catch (InvalidOperationException) { return false; }
        }

        private void Drop()
        {
            var app = _app;
            _app = null;
            _pid = 0;
            _started = false;
            CorelBridge.Attach(null);
            if (_process != null) _process.Dispose();
            _process = null;
            if (app == null) return;
            try { Marshal.FinalReleaseComObject(app); }
            catch (Exception ex) { Log.Warn("Could not let go of CorelDRAW: " + ex.Message); }
        }

        private void Connect()
        {
            var progId = CorelInstall.ProgId;
            var type = Type.GetTypeFromProgID(progId);
            if (type == null)
                throw new InvalidOperationException(
                    progId + " is not installed on this PC, or Windows does not know it: open CorelDRAW once by hand.");

            var asked = DateTime.Now;
            _abandoned = null;
            var app = _settings.Background ? InTurn(() => Create(type)) : Create(type);
            var process = ProcessOf(app);
            if (_settings.Background) process = OnThisDesktop(app, process);
            var started = process != null && process.StartTime >= asked.AddSeconds(-1);

            _app = app;
            _process = process;
            _pid = process == null ? 0 : process.Id;
            _started = started;
            CorelBridge.Attach(app);

            if (started && !_settings.Background) app.Visible = true;
            Adopt();
            Log.Info((started ? "Started" : "Attached to") + " CorelDRAW " + app.Version + " (process " + _pid + ").");
            if (started)
                Notes.Add("CorelDRAW was started for this call" + (_settings.Background ? ", in the background" : "") +
                          "; nothing is open in it.");
        }

        /// <summary>
        /// In the background the server works in the CorelDRAW of its own desktop and in no other: one a person or another
        /// session works in, should Windows ever hand it over, is let go untouched.
        /// </summary>
        private static Process OnThisDesktop(corel.Application app, Process process)
        {
            var here = NativeWindows.ProgramsHere(Program);
            if (process == null && here.Length == 1) return Process.GetProcessById(here[0]);
            if (process != null && here.Contains(process.Id)) return process;
            if (process != null) process.Dispose();
            Marshal.FinalReleaseComObject(app);
            throw new InvalidOperationException(
                "Windows answered with a CorelDRAW that is not this session's own (somebody else works in it), so nothing " +
                "was done. Tell the person that CorelDRAW can work in the background here only while no other is open.");
        }

        /// <summary>
        /// Windows starts one CorelDRAW at a time, and a session that asks meanwhile waits for another's: so that none is
        /// handed the one another has just started, those in the background start in turn.
        /// </summary>
        private static corel.Application InTurn(Func<corel.Application> create)
        {
            using (var turn = new Mutex(false, @"Local\CorelMcp.Start"))
            {
                bool mine;
                try { mine = turn.WaitOne(StartPatience); }
                catch (AbandonedMutexException) { mine = true; } // the one before ended while it started
                try { return create(); }
                finally { if (mine) turn.ReleaseMutex(); }
            }
        }

        /// <summary>COM gives up on a program sooner than CorelDRAW may take to start: ask until it is there.</summary>
        private corel.Application Create(Type type)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                try
                {
                    return (corel.Application)Activator.CreateInstance(type);
                }
                catch (COMException ex)
                {
                    Log.Warn("CorelDRAW did not answer: " + ex.Message);
                    if (_abandoned != null) throw new InvalidOperationException(_abandoned);
                    if (watch.Elapsed < StartPatience)
                    {
                        Thread.Sleep(1000);
                        continue;
                    }
                    throw new InvalidOperationException(
                        "CorelDRAW did not start or does not answer (" + ex.Message + ")." + Showing());
                }
            }
        }

        /// <summary>The dialog a CorelDRAW stands at that doesn't answer yet: its sign-in, a licence that ran out.</summary>
        internal static Dialog DialogAtStart()
        {
            return NativeWindows.ProgramsHere(Program).Select(NativeWindows.DialogOf)
                .FirstOrDefault(dialog => dialog != null);
        }

        /// <summary>
        /// On a desktop that is this server's own: whatever CorelDRAW is on it ends with the server, one that has only
        /// begun to start too. Asked again and again while one starts, from any thread.
        /// </summary>
        public void Adopt()
        {
            if (!_settings.Owner) return;
            foreach (var pid in NativeWindows.ProgramsHere(Program))
            {
                lock (_adopted)
                    if (!_adopted.Add(pid)) continue;
                try
                {
                    using (var process = Process.GetProcessById(pid)) JobObject.Own(process);
                }
                catch (Exception ex)
                {
                    Log.Warn("CorelDRAW " + pid + " may outlive the server: " + ex.Message);
                }
            }
        }

        /// <summary>
        /// End a CorelDRAW nobody sees that stops at a dialog as it starts, for no one can answer it there; returns what
        /// to tell the caller. The call that starts it fails with the same words, once COM gives up on the program.
        /// </summary>
        public string Abandon(Dialog dialog)
        {
            var told = "CorelDRAW cannot work in the background yet: it stops at \"" + dialog.Text + "\" as it starts. A " +
                       "person has to open CorelDRAW on this PC and answer it (sign in, or the licence); tell them, and " +
                       "don't try again before that.";
            _abandoned = told;
            EndHere("stands at: " + dialog.Text);
            return told;
        }

        /// <summary>
        /// End a CorelDRAW nobody sees that has held a call past its time: nobody else could. The call fails then, and the
        /// next one starts CorelDRAW anew.
        /// </summary>
        public void EndHung()
        {
            Notes.Add("CorelDRAW had not answered this call for " + _settings.Timeout.TotalSeconds +
                      " s; nobody sees it, so it was ended.");
            EndHere("does not answer");
        }

        /// <summary>Whether a CorelDRAW is on this desktop, whoever started it.</summary>
        public static bool AnyHere()
        {
            return NativeWindows.ProgramsHere(Program).Length > 0;
        }

        private static void EndHere(string why)
        {
            foreach (var pid in NativeWindows.ProgramsHere(Program))
            {
                Log.Warn("Ending CorelDRAW " + pid + ", which " + why);
                try
                {
                    using (var process = Process.GetProcessById(pid)) process.Kill();
                }
                catch (Exception ex)
                {
                    Log.Warn("Could not end it: " + ex.Message);
                }
            }
        }

        private static string Showing()
        {
            var dialog = DialogAtStart();
            return dialog == null ? ""
                : " It waits at a dialog that a person must answer: \"" + dialog.Text + "\".";
        }

        private static Process ProcessOf(corel.Application app)
        {
            try
            {
                var pid = NativeWindows.ProcessOf(app.AppWindow.Handle);
                return pid == 0 ? null : Process.GetProcessById(pid);
            }
            catch (Exception ex)
            {
                Log.Warn("Could not tell which process CorelDRAW is: " + ex.Message);
                return null;
            }
        }

        /// <summary>Whether a call failed because CorelDRAW is no longer there.</summary>
        public static bool IsGone(Exception failure)
        {
            var com = failure as COMException;
            return com != null && Gone.Contains(com.ErrorCode);
        }

        /// <summary>Run a call in a CorelDRAW that is there; its failures say what to do about them.</summary>
        public object Call(Func<object> work)
        {
            Ensure();
            try
            {
                return work();
            }
            catch (COMException ex)
            {
                var told = Explain(ex);
                if (told == ex) throw;
                throw told;
            }
        }

        private Exception Explain(COMException failure)
        {
            if (IsGone(failure))
            {
                Drop();
                return new InvalidOperationException(
                    "CorelDRAW ended during this call: what was not saved is lost. The next call starts it again with " +
                    "nothing open; open the file, see what is there, and don't repeat the same call unchanged.", failure);
            }
            if (Busy.Contains(failure.ErrorCode))
                return new InvalidOperationException(
                    "CorelDRAW is busy and refused the call for " + MessageFilter.Patience.TotalSeconds + " s." +
                    Showing(), failure);
            return failure;
        }

        /// <summary>
        /// End the CorelDRAW, one that is nobody's but the server's: the caller sees to that. A document that has its file is
        /// saved first when asked; the rest is let go without a question. Its documents closed, it is ended and not quit:
        /// so it never writes its settings and workspace over those of the CorelDRAW a person works in.
        /// </summary>
        public void End(bool save, List<string> saved, List<string> lost)
        {
            var app = _app;
            if (app == null) return;
            for (var i = app.Documents.Count; i >= 1; i--)
            {
                var doc = app.Documents[i];
                if (doc.Dirty)
                {
                    var file = doc.FullFileName;
                    if (save && DocumentTools.HasItsFile(doc))
                    {
                        doc.Save();
                        saved.Add(file);
                    }
                    else
                    {
                        lost.Add(string.IsNullOrEmpty(file) ? doc.Name : file);
                        doc.Dirty = false;
                    }
                }
                doc.Close();
            }
            var process = _process;
            _process = null; // kept until it has ended
            if (process == null) app.Quit();
            Drop();
            if (process == null) return;
            using (process)
            {
                try { process.Kill(); }
                catch (InvalidOperationException) { return; } // it has ended by itself
                process.WaitForExit(15000);
            }
        }
    }
}
