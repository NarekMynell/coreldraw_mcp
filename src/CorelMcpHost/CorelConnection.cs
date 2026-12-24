using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CorelMcp.Corel;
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

        /// <summary>Whose turn it is to start one, among all the servers of this person.</summary>
        internal const string Turn = @"Local\CorelMcp.Start";

        /// <summary>How long one that answers may take to have a window, which tells which process it is.</summary>
        internal static TimeSpan WindowPatience = TimeSpan.FromSeconds(5);

        /// <summary>How long one that no longer answers may take to be gone, before it is ended or asked again.</summary>
        internal static TimeSpan EndPatience = TimeSpan.FromSeconds(5);

        /// <summary>The title of the window in which Corel asks for an account or a licence as CorelDRAW starts.</summary>
        private const string SignIn = "CorelDRAW Graphics Suite";

        private readonly HostSettings _settings;
        private readonly HashSet<int> _adopted = new HashSet<int>();
        private volatile string _abandoned;
        private corel.Application _app;
        private Process _process;
        private volatile int _pid;
        private volatile bool _started;
        private volatile IntPtr _main;
        private volatile HashSet<IntPtr> _shown = new HashSet<IntPtr>();

        /// <summary>What attaches to a CorelDRAW, or starts one, and holds it; a test may put its own.</summary>
        internal Action Attach;

        public CorelConnection(HostSettings settings)
        {
            _settings = settings;
            Attach = Connect;
        }

        /// <summary>The CorelDRAW's process; 0 while there is none.</summary>
        public int Pid { get { return _pid; } }

        /// <summary>Whether this server started it: then nobody else works in it.</summary>
        public bool Started { get { return _started; } }

        /// <summary>Before each call: attached to a CorelDRAW that answers, with its document in millimetres.</summary>
        private void Ensure()
        {
            var cut = _app != null && !Answers() && Lose();
            if (_app != null) return;
            Attach();
            WorkingUnit.Apply(_app);
            if (cut)
                Notes.Add("The link to CorelDRAW had broken and was made anew: see what is open in it before you go on.");
        }

        /// <summary>Whether it is there; its active document is in the working unit from here on.</summary>
        private bool Answers()
        {
            if (!Runs()) return false;
            try
            {
                WorkingUnit.Apply(_app);
                return true;
            }
            catch (COMException ex) when (IsGone(ex))
            {
                return false;
            }
        }

        private bool Runs()
        {
            try { return _process == null || !_process.HasExited; }
            catch (InvalidOperationException) { return false; }
        }

        /// <summary>
        /// Let go of a CorelDRAW that answers no more; whether it stands all the same, in sight of its person. One that is
        /// being closed takes a moment to be gone, and one nobody sees is ended: nobody can reach what is in it.
        /// </summary>
        private bool Lose()
        {
            var process = _process;
            _process = null; // kept until it is known what becomes of it
            Drop();
            var stands = false;
            if (process != null)
                using (process)
                    Try("What became of CorelDRAW is not known", () => stands = !process.WaitForExit((int)EndPatience.TotalMilliseconds));
            if (stands && !_settings.Background) return true;
            if (stands) EndHere("answers no more");
            Notes.Add("CorelDRAW was closed or ended since the last call; what was not saved is lost.");
            return false;
        }

        private void Drop()
        {
            var app = _app;
            _app = null;
            _pid = 0;
            _main = IntPtr.Zero;
            _started = false;
            CorelBridge.Attach(null);
            if (_process != null) _process.Dispose();
            _process = null;
            if (app != null) LetGo(app);
        }

        private static void LetGo(corel.Application app)
        {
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
            var app = InTurn(() => Create(type), StartPatience);
            var process = OnThisDesktop(app, ProcessOf(app));
            var started = process != null && process.StartTime >= asked.AddSeconds(-1);
            Hold(app, process, started);

            if (started && !_settings.Background) app.Visible = true;
            if (!started) Mend(app);
            Adopt();
            Log.Info((started ? "Started" : "Attached to") + " CorelDRAW " + app.Version + " (process " + _pid + ").");
            if (started)
                Notes.Add("CorelDRAW was started for this call" + (_settings.Background ? ", in the background" : "") +
                          "; nothing is open in it.");
        }

        /// <summary>The calls go to this CorelDRAW from now on.</summary>
        internal void Hold(corel.Application app, Process process, bool started)
        {
            _app = app;
            _process = process;
            _started = started;
            if (process != null)
            {
                _main = MainWindowOf(app, process.Id);
                _shown = NativeWindows.Shown(process.Id);
            }
            _pid = process == null ? 0 : process.Id; // last: whoever looks for a question goes by it
            CorelBridge.Attach(app);
        }

        /// <summary>The window of CorelDRAW itself, of all that are its process's; none when it doesn't say.</summary>
        private static IntPtr MainWindowOf(corel.Application app, int pid)
        {
            try
            {
                var window = app.AppWindow.Handle;
                return NativeWindows.ProcessOf(window) == pid ? new IntPtr(window) : IntPtr.Zero;
            }
            catch (Exception ex)
            {
                Log.Warn("CorelDRAW does not say which window is its own: " + ex.Message);
                return IntPtr.Zero;
            }
        }

        /// <summary>
        /// A session that was ended in the midst of its code leaves the CorelDRAW a person works in with a screen that no
        /// longer changes and an undo step still open: whoever comes next sets it right.
        /// </summary>
        internal static void Mend(corel.Application app)
        {
            Try("A screen that stands still may stay so", () =>
            {
                if (!app.Optimization) return;
                Log.Warn("CorelDRAW was left with its screen still: set right.");
                var doc = app.ActiveDocument;
                if (doc != null) Try("An undo step may stay open", doc.EndCommandGroup);
                app.Optimization = false;
                app.Refresh();
            });
        }

        /// <summary>
        /// The server works in the CorelDRAW of its own desktop and in no other: one that a person, or another session in
        /// the background, works in, should Windows ever hand it over, is let go untouched.
        /// </summary>
        internal Process OnThisDesktop(corel.Application app, Process process)
        {
            var here = NativeWindows.ProgramsHere(Program);
            if (process == null && here.Length == 1) return Process.GetProcessById(here[0]);
            if (process != null && here.Contains(process.Id)) return process;
            // It doesn't say which it is, and the person has some on their screen: they see which one answers.
            if (process == null && !_settings.Background && here.Length > 0) return null;
            if (process != null) process.Dispose();
            LetGo(app);
            throw new InvalidOperationException(_settings.Background
                ? "Windows answered with a CorelDRAW that is not this session's own (somebody else works in it), so " +
                  "nothing was done. Tell the person that CorelDRAW can work in the background here only while no other " +
                  "is open."
                : "Windows answered with a CorelDRAW that works in the background for somebody else, so nothing was done. " +
                  "Try again in a moment, or ask the person to open CorelDRAW.");
        }

        /// <summary>
        /// Windows starts one CorelDRAW at a time, and a session that asks meanwhile waits for another's: so that none is
        /// handed the one another has just started, they start in turn.
        /// </summary>
        internal static corel.Application InTurn(Func<corel.Application> create, TimeSpan patience)
        {
            using (var turn = new Mutex(false, Turn))
            {
                bool mine;
                try { mine = turn.WaitOne(patience); }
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

        /// <summary>What CorelDRAW asks now, seen from its windows; null when it asks nothing. From any thread.</summary>
        public Dialog Question()
        {
            var pid = _pid;
            if (pid == 0) return AtStart(_settings.Background);
            return _settings.Background ? NativeWindows.QuestionOf(pid, _main, _shown) : NativeWindows.DialogOf(pid);
        }

        /// <summary>The dialog a CorelDRAW stands at that doesn't answer yet: its sign-in, a drawing to recover.</summary>
        private static Dialog AtStart(bool unseen)
        {
            return NativeWindows.ProgramsHere(Program)
                .Select(pid => unseen ? NativeWindows.QuestionAtStart(pid) : NativeWindows.DialogOf(pid))
                .FirstOrDefault(dialog => dialog != null);
        }

        /// <summary>Whether Corel asks there for its account or its licence.</summary>
        internal static bool IsSignIn(Dialog dialog)
        {
            return dialog.Kind == NativeWindows.WindowsDialog && dialog.Title == SignIn;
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
        /// End a CorelDRAW nobody sees that asks something as it starts. No one can answer there, and it isn't closed either:
        /// a Cancel may be an answer that costs the person something, the backups of a drawing among it. Returns what to tell
        /// the caller. The call that starts it fails with the same words, once COM gives up on the program.
        /// </summary>
        public Held Abandon(Dialog dialog)
        {
            var signIn = IsSignIn(dialog);
            var told = "CorelDRAW cannot work in the background yet: it stops at \"" + dialog.Text + "\" as it starts. A " +
                       "person has to open CorelDRAW on this PC and " + (signIn ? "sign in there, or see to its licence"
                           : "answer it, for the answer is theirs") + "; tell them, and don't try again before that.";
            _abandoned = told;
            EndHere("stands at: " + dialog.Text);
            return new Held { Told = told, Why = signIn ? "sign_in" : "question", Asks = dialog.Text };
        }

        /// <summary>End a CorelDRAW nobody sees that stands at a window which won't be closed; the call fails then.</summary>
        public void EndStuck(Dialog dialog)
        {
            Notes.Add("CorelDRAW stood at \"" + dialog.Text + "\" and would not let it be closed; nobody sees it, so it was " +
                      "ended.");
            EndHere("stands for good at: " + dialog.Text);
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

        /// <summary>What can be seen of a CorelDRAW that doesn't answer, for whoever is told of it.</summary>
        private string Showing()
        {
            var dialog = Question();
            if (dialog != null) return " It waits at a dialog that a person must answer: \"" + dialog.Text + "\".";
            var titles = NativeWindows.ProgramsHere(Program).SelectMany(NativeWindows.TitlesOf).Distinct().ToArray();
            return titles.Length == 0 ? "" : " Its windows: \"" + string.Join("\", \"", titles) + "\".";
        }

        /// <summary>The process of a CorelDRAW, by its window; null when it has none even after a while.</summary>
        internal static Process ProcessOf(corel.Application app)
        {
            var watch = Stopwatch.StartNew();
            while (true)
            {
                var why = "it has no window";
                try
                {
                    var pid = NativeWindows.ProcessOf(app.AppWindow.Handle);
                    if (pid != 0) return Process.GetProcessById(pid);
                }
                catch (Exception ex)
                {
                    why = ex.Message;
                }
                if (watch.Elapsed >= WindowPatience)
                {
                    Log.Warn("Could not tell which process CorelDRAW is: " + why);
                    return null;
                }
                Thread.Sleep(100);
            }
        }

        /// <summary>Whether a call failed because CorelDRAW is no longer there.</summary>
        public static bool IsGone(Exception failure)
        {
            var com = failure as COMException;
            return com != null && Gone.Contains(com.ErrorCode);
        }

        /// <summary>
        /// Whether CorelDRAW is no longer there, by what a call failed with: a document that was closed, or a shape that was
        /// deleted, answers just as one that has ended does.
        /// </summary>
        public bool IsLost(Exception failure)
        {
            if (!IsGone(failure)) return false;
            if (_app == null) return true;
            try { return !Answers(); }
            catch (COMException) { return false; } // it is there, and busy
        }

        /// <summary>Run a call in a CorelDRAW that is there; its failures say what to do about them.</summary>
        public object Call(Func<object> work)
        {
            try
            {
                Ensure();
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
                if (!IsLost(failure))
                    return new InvalidOperationException(
                        "What this call held on to is no longer there (a document that was closed, a shape that was " +
                        "deleted): " + failure.Message, failure);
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
        /// End the CorelDRAW, one that is nobody's but the server's: the caller sees to that, and to what must be saved
        /// before (<see cref="Unsaved"/>). Returns the documents whose changes went with it. Its documents closed, it is
        /// ended and not quit: so it never writes its settings and workspace over those of the CorelDRAW a person works in.
        /// </summary>
        public List<string> End()
        {
            var lost = new List<string>();
            var app = _app;
            if (app == null) return lost;
            Try("Its documents stay open as CorelDRAW ends", () =>
            {
                for (var i = app.Documents.Count; i >= 1; i--)
                {
                    var at = i;
                    Try("A document stays open as CorelDRAW ends", () => LetGo(app.Documents[at], lost));
                }
            });
            var process = _process;
            _process = null; // kept until it has ended
            if (process == null) Try("CorelDRAW may stay open", app.Quit);
            Drop();
            if (process == null) return lost;
            using (process)
                Try("CorelDRAW may stay open", () =>
                {
                    if (process.HasExited) return;
                    process.Kill();
                    process.WaitForExit(15000);
                });
            return lost;
        }

        /// <summary>One step of an end, which goes on whatever becomes of the step.</summary>
        private static void Try(string otherwise, Action step)
        {
            try { step(); }
            catch (Exception ex) { Log.Warn(otherwise + ": " + ex.Message); }
        }

        /// <summary>Close a document without a question; its changes, if any, are lost.</summary>
        private static void LetGo(corel.Document doc, List<string> lost)
        {
            if (doc.Dirty)
            {
                lost.Add(string.IsNullOrEmpty(doc.FullFileName) ? doc.Name : doc.FullFileName);
                doc.Dirty = false;
            }
            doc.Close();
        }

        /// <summary>The server ends, and the CorelDRAW that is its own with it: what is not saved goes into a folder.</summary>
        public void Leave()
        {
            try
            {
                var kept = Unsaved.Save(_app, _settings.Unsaved);
                if (kept["saved"].Count + kept["failed"].Count > 0) Log.Info("As the server ends: " + kept);
            }
            catch (Exception ex)
            {
                Log.Warn("What was not saved is lost: " + ex.Message);
            }
            End();
        }
    }
}
