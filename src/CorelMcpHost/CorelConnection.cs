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
    /// <see cref="Pid"/>, <see cref="Started"/> and <see cref="Called"/> runs on the bridge's thread.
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

        /// <summary>The title of the window in which Corel speaks of its account and its licence as CorelDRAW starts.</summary>
        private const string Corels = "CorelDRAW Graphics Suite";

        private readonly HostSettings _settings;
        private readonly HashSet<int> _adopted = new HashSet<int>();
        private volatile string _abandoned;
        private corel.Application _app;
        private Process _process;
        private volatile int _pid;
        private volatile bool _started;
        private volatile bool _called;
        private volatile IntPtr _main;
        private volatile HashSet<IntPtr> _shown = new HashSet<IntPtr>();

        /// <summary>What attaches to a CorelDRAW, or starts one, and holds it; a test may put its own.</summary>
        internal Action Attach;

        /// <summary>
        /// What this CorelDRAW told as it started, in windows nobody saw that were let go on: a person should hear of it.
        /// </summary>
        public volatile string[] Told = new string[0];

        public CorelConnection(HostSettings settings)
        {
            _settings = settings;
            Attach = Connect;
        }

        /// <summary>The CorelDRAW's process; 0 while there is none. One whose link broke is it for as long as it stands.</summary>
        public int Pid { get { return _pid; } }

        /// <summary>Whether this server started it: then nobody else works in it.</summary>
        public bool Started { get { return _started; } }

        /// <summary>Whether a call is in it now, or on its way there: a long one may do other things too.</summary>
        public bool Called { get { return _called; } }

        /// <summary>Before each call: attached to a CorelDRAW that answers, with its document in millimetres.</summary>
        private void Ensure()
        {
            if (IsOver())
            {
                Drop();
                Notes.Add("CorelDRAW was closed or ended since the last call; what was not saved is lost.");
            }
            if (_app != null) return;
            if (_pid == 0) Begin();
            else AttachAnew();
            WorkingUnit.Apply(_app);
        }

        /// <summary>Attach to one, or start one: what the one before told is over.</summary>
        private void Begin()
        {
            Told = new string[0];
            Attach();
        }

        /// <summary>
        /// Ask a CorelDRAW that stands for a new link. When it gives none, one that nobody sees is ended, and the next
        /// takes its place.
        /// </summary>
        private void AttachAnew()
        {
            var pid = _pid;
            var started = _started;
            try
            {
                Attach();
            }
            catch (Exception ex) when (_settings.Background)
            {
                EndHere("lets nobody in any more: " + ex.Message);
                Drop();
                Notes.Add("CorelDRAW let nobody in any more, so it was ended; nobody sees it, and what was not saved is lost.");
                Begin();
                return;
            }
            if (_pid == pid) _started = started;
            Notes.Add(_pid == pid
                ? "The link to CorelDRAW had broken and was made anew: see what is open in it before you go on."
                : "The link to CorelDRAW had broken, and this is another one: what was open in the first can't be reached " +
                  "from here any more.");
        }

        /// <summary>
        /// Whether the CorelDRAW the calls went to is there no more. One that is there and can't be called has lost its link,
        /// now or in an earlier call, and has to be asked for a new one.
        /// </summary>
        private bool IsOver()
        {
            return _app != null ? !Answers() && !Stands() : _pid != 0 && !Runs();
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
        /// The link broke: whether the CorelDRAW stands all the same, and can be asked for a new one. One that is being
        /// closed takes a moment to be gone. One nobody sees that hangs is ended: nobody can reach what is in it.
        /// </summary>
        private bool Stands()
        {
            Unlink();
            var stands = false;
            if (_process != null)
                Try("What became of CorelDRAW is not known",
                    () => stands = !_process.WaitForExit((int)EndPatience.TotalMilliseconds));
            if (stands && _settings.Background && _main != IntPtr.Zero && !NativeWindows.Listens(_main))
            {
                EndHere("answers no more");
                stands = false;
            }
            if (!stands) Drop();
            return stands;
        }

        /// <summary>No call goes to it any more.</summary>
        private void Unlink()
        {
            var app = _app;
            _app = null;
            CorelBridge.Attach(null);
            if (app != null) LetGo(app);
        }

        /// <summary>There is none any more, as far as this server knows.</summary>
        private void Drop()
        {
            Unlink();
            _pid = 0;
            _main = IntPtr.Zero;
            _started = false;
            if (_process != null) _process.Dispose();
            _process = null;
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
            if (!started) Mend(app, _pid);
            Adopt();
            Log.Info((started ? "Started" : "Attached to") + " CorelDRAW " + app.Version + " (process " + _pid + ").");
            if (started)
                Notes.Add("CorelDRAW was started for this call" + (_settings.Background ? ", in the background" : "") +
                          "; nothing is open in it.");
        }

        /// <summary>The calls go to this CorelDRAW from now on.</summary>
        internal void Hold(corel.Application app, Process process, bool started)
        {
            if (_process != null && _process != process) _process.Dispose(); // one whose link broke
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
        /// longer changes and an undo step still open: whoever comes next sets it right, unless another session is at work
        /// there now.
        /// </summary>
        internal static void Mend(corel.Application app, int pid)
        {
            Try("A screen that stands still may stay so", () =>
            {
                if (!app.Optimization || AtWork.Anyone(pid)) return;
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
                    return Driven(Activator.CreateInstance(type));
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

        /// <summary>
        /// CorelDRAW by its object model, which Windows must know to carry a call into another program. A newer CorelDRAW
        /// takes the older one's registration over as it is installed, and takes it along when it is removed.
        /// </summary>
        internal static corel.Application Driven(object started)
        {
            try
            {
                return (corel.Application)started;
            }
            catch (InvalidCastException ex)
            {
                throw new InvalidOperationException(
                    "Windows no longer knows the object model of " + CorelInstall.Name + ", so no program can drive it. That " +
                    "is what a newer CorelDRAW leaves behind when it is removed. A person has to repair it on this PC, once: " +
                    "Control Panel, Programs and Features, CorelDRAW Graphics Suite, Uninstall/Change, Repair; tell them, " +
                    "and don't try again before that. (" + ex.Message + ")", ex);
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

        /// <summary>Whether that is Corel's own window, the one for its account and its licence.</summary>
        internal static bool IsCorels(Dialog dialog)
        {
            return dialog.Kind == NativeWindows.WindowsDialog && dialog.Title == Corels;
        }

        /// <summary>
        /// Whether Corel asks there for its account, its licence or a yes to its terms: whatever it shows without a way on.
        /// </summary>
        private static bool IsSignIn(Dialog dialog)
        {
            return IsCorels(dialog) && (dialog.Page == null || dialog.Page.WayOn == null);
        }

        /// <summary>See what Corel's window shows, in its words too: Windows knows no more of it than its title.</summary>
        internal static void Read(Dialog dialog)
        {
            dialog.Page = CorelPage.In(dialog.Handle);
            if (dialog.Page.Words.Length == 0) return;
            var text = dialog.Title + ": " + dialog.Page.Words;
            dialog.Text = text.Length > 600 ? text.Substring(0, 600) + "..." : text;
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
                    using (var process = Process.GetProcessById(pid))
                    {
                        process.Kill();
                        // Until it is gone, whoever asks for a CorelDRAW may be handed this one.
                        process.WaitForExit((int)EndPatience.TotalMilliseconds);
                    }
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
            _called = true;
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
            finally
            {
                _called = false;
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
                return new InvalidOperationException(Stands()
                    ? "The link to CorelDRAW broke during this call, and CorelDRAW itself stands. The next call makes the " +
                      "link anew: see then what this one has done, before you do any of it again."
                    : "CorelDRAW ended during this call: what was not saved is lost. The next call starts it again with " +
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
            if (_pid == 0 && app == null) return lost;
            if (app != null)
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
            if (process == null && app != null) Try("CorelDRAW may stay open", app.Quit);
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

        /// <summary>
        /// The server ends, and the CorelDRAW that is its own with it: what is not saved goes into a folder, over a new link
        /// where the one before broke.
        /// </summary>
        public void Leave()
        {
            Try("What is not saved can't be reached", () =>
            {
                if (!IsOver() && _app == null && _pid != 0) Attach();
            });
            if (_app != null) try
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
