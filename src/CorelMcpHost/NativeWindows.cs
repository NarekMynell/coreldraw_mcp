using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace CorelMcp.Host
{
    /// <summary>A window that stops its program until somebody answers it.</summary>
    internal sealed class Dialog
    {
        public IntPtr Handle;

        /// <summary>The process whose it is.</summary>
        public int Pid;

        public string Title;

        /// <summary>The name of its class: what Windows, or the program, made it as.</summary>
        public string Kind;

        /// <summary>Its title, its words and its buttons, in one line; what it is, when it has none.</summary>
        public string Text;

        /// <summary>
        /// Whether it asks something for certain: Windows' own dialog with more than a Cancel to press. Any other window may
        /// only show how far a work is.
        /// </summary>
        public bool Asks;

        /// <summary>
        /// What it says, where it only tells something: a message of Windows' own with one button, and nothing else to choose
        /// from or to fill in. Null for any other window: closed, it might cost somebody something.
        /// </summary>
        public string Tells;

        /// <summary>What Corel's own window shows as CorelDRAW starts; null for any other, and until it is asked for.</summary>
        public CorelPage Page;
    }

    /// <summary>The windows of a program on this process's desktop, asked of Windows and not of the program.</summary>
    internal static class NativeWindows
    {
        private const uint Owner = 4;
        private const uint WmClose = 0x0010;
        private const uint WmCommand = 0x0111;
        private const uint WmGetText = 0x000D;
        private const uint WmKeyDown = 0x0100;
        private const uint WmKeyUp = 0x0101;
        private const int Escape = 0x1B;
        private const uint WmNull = 0x0000;
        private const uint AbortIfHung = 0x0002;
        private const int Style = -16;
        private const int Caption = 0x00C00000;
        private const int Sizing = 0x00040000 | 0x00010000; // a frame to drag, a box to fill the screen
        private const int ButtonKind = 0x0F;

        /// <summary>The class of Windows' own dialogs.</summary>
        internal const string WindowsDialog = "#32770";

        /// <summary>The answers tried on a message box that has no Cancel: No, OK, Ignore, Abort.</summary>
        private static readonly int[] Answers = { 7, 1, 5, 3 };

        /// <summary>The buttons of Windows' own that answer a question: those, and Yes, Retry, Close, Try again, Continue.</summary>
        private static readonly int[] Questions = { 7, 1, 5, 3, 6, 4, 8, 10, 11 };

        /// <summary>The dialog the program waits at, the innermost if there are several; null when there is none.</summary>
        public static Dialog DialogOf(int pid)
        {
            return First(pid, window => IsDialog(window, true));
        }

        /// <summary>
        /// The same in a program nobody sees. Its main window, which may not be shown at all, is never it. Beside a dialog, it
        /// is any window with words that stands while the main one takes no input, or that wasn't there before: a program that
        /// draws its own, as CorelDRAW does, need not tell Windows that it waits.
        /// </summary>
        public static Dialog QuestionOf(int pid, IntPtr main, ICollection<IntPtr> before)
        {
            var dialog = First(pid, window => window != main && IsDialog(window, false));
            if (dialog != null || main == IntPtr.Zero) return dialog;
            var held = !IsWindowEnabled(main);
            return First(pid, window => window != main && (held || !before.Contains(window)) && HasTitle(window));
        }

        /// <summary>
        /// The same in one that has yet to say which of its windows is the main one: that one can be made larger, a
        /// question has a title and cannot.
        /// </summary>
        public static Dialog QuestionAtStart(int pid)
        {
            return First(pid, window => IsDialog(window, false)) ?? First(pid, window =>
            {
                var style = GetWindowLong(window, Style);
                return (style & Caption) == Caption && (style & Sizing) != Sizing && HasTitle(window);
            });
        }

        /// <summary>The windows of a program that are shown now.</summary>
        public static HashSet<IntPtr> Shown(int pid)
        {
            var shown = new HashSet<IntPtr>();
            Each(pid, window => { shown.Add(window); return true; });
            return shown;
        }

        /// <summary>What the titles of its windows say.</summary>
        public static string[] TitlesOf(int pid)
        {
            return Shown(pid).Select(TitleOf).Where(title => title.Length > 0).Distinct().ToArray();
        }

        /// <summary>The first of the program's windows, from the top down, that is this and takes input.</summary>
        private static Dialog First(int pid, Func<IntPtr, bool> isIt)
        {
            Dialog found = null;
            Each(pid, window =>
            {
                if (!IsWindowEnabled(window) || !isIt(window)) return true;
                var kind = KindOf(window);
                var text = TextOf(window);
                found = new Dialog
                {
                    Handle = window, Pid = pid, Title = TitleOf(window), Kind = kind,
                    Text = text.Length > 0 ? text : "a window without words (" + kind + ")",
                    Asks = kind == WindowsDialog && Questions.Any(button => Offers(window, button)),
                    Tells = kind == WindowsDialog ? MessageOf(window) : null
                };
                return false;
            });
            return found;
        }

        /// <summary>Go through the windows a program shows, from the top down, for as long as the visitor says so.</summary>
        private static void Each(int pid, Func<IntPtr, bool> visit)
        {
            EnumWindows((window, _) =>
            {
                uint owner;
                GetWindowThreadProcessId(window, out owner);
                return owner != (uint)pid || !IsWindowVisible(window) || visit(window);
            }, IntPtr.Zero);
        }

        /// <summary>The processes of a program that have a window, shown or not, on this process's desktop.</summary>
        public static int[] ProgramsHere(string program)
        {
            var pids = new HashSet<int>();
            EnumWindows((window, _) =>
            {
                uint pid;
                GetWindowThreadProcessId(window, out pid);
                pids.Add((int)pid);
                return true;
            }, IntPtr.Zero);
            return Process.GetProcessesByName(program).Select(process =>
            {
                using (process) return process.Id;
            }).Where(pids.Contains).ToArray();
        }

        /// <summary>
        /// Windows' own dialog class, or a window that has disabled the one it belongs to, as every modal one does. In a
        /// program that is seen, that one is in sight.
        /// </summary>
        private static bool IsDialog(IntPtr window, bool seen)
        {
            var parent = GetWindow(window, Owner);
            if (parent != IntPtr.Zero && !IsWindowEnabled(parent) && (!seen || IsWindowVisible(parent))) return true;
            return KindOf(window) == WindowsDialog;
        }

        /// <summary>The first window of this class inside another; zero when there is none.</summary>
        public static IntPtr Within(IntPtr window, string kind)
        {
            var found = IntPtr.Zero;
            EnumChildWindows(window, (child, _) =>
            {
                if (KindOf(child) != kind) return true;
                found = child;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Whether a dialog has this button to press now: one at work may hide it, or grey it out.</summary>
        private static bool Offers(IntPtr dialog, int button)
        {
            var there = GetDlgItem(dialog, button);
            return there != IntPtr.Zero && IsWindowVisible(there) && IsWindowEnabled(there);
        }

        /// <summary>
        /// What a dialog of Windows' own says that only tells something (<see cref="Dialog.Tells"/>); null when it offers a
        /// choice, holds anything but words and that one button, or says nothing Windows can read.
        /// </summary>
        private static string MessageOf(IntPtr dialog)
        {
            var words = new List<string>();
            var buttons = 0;
            var more = false;
            EnumChildWindows(dialog, (child, _) =>
            {
                if (!IsWindowVisible(child)) return true;
                var kind = KindOf(child);
                if (kind == "Button" && (GetWindowLong(child, Style) & ButtonKind) <= 1 && IsWindowEnabled(child)) buttons++;
                // What can't be read, now or ever, may ask anything.
                else if (kind != "Static" || !Say(child, words)) more = true;
                return !more;
            }, IntPtr.Zero);
            return more || buttons != 1 || words.Count == 0 ? null : TitleOf(dialog) + ": " + string.Join(" ", words);
        }

        /// <summary>
        /// Whether a program takes what is sent to this window of its own: one that hangs, or that a fault has stopped,
        /// does not.
        /// </summary>
        public static bool Listens(IntPtr window)
        {
            IntPtr said;
            return SendMessageTimeout(window, WmNull, IntPtr.Zero, null, AbortIfHung, 2000, out said) != IntPtr.Zero;
        }

        private static string KindOf(IntPtr window)
        {
            var name = new StringBuilder(256);
            GetClassName(window, name, name.Capacity);
            return name.ToString();
        }

        /// <summary>
        /// Close it as Cancel does; a message box that has none gets its most careful answer, any other window Escape.
        /// </summary>
        public static void Dismiss(Dialog dialog)
        {
            PostMessage(dialog.Handle, WmClose, IntPtr.Zero, IntPtr.Zero);
            for (var i = 0; i < 10; i++)
            {
                System.Threading.Thread.Sleep(50);
                if (!IsWindow(dialog.Handle) || !IsWindowVisible(dialog.Handle)) return;
            }
            foreach (var answer in Answers)
            {
                if (!Offers(dialog.Handle, answer)) continue;
                PostMessage(dialog.Handle, WmCommand, new IntPtr(answer), IntPtr.Zero);
                return;
            }
            var to = FocusIn(dialog.Handle);
            PostMessage(to, WmKeyDown, new IntPtr(Escape), new IntPtr(0x00010001));
            PostMessage(to, WmKeyUp, new IntPtr(Escape), new IntPtr(unchecked((int)0xC0010001)));
        }

        /// <summary>What a key pressed in the window goes to: the field in hand, else the window itself.</summary>
        private static IntPtr FocusIn(IntPtr window)
        {
            uint pid;
            var input = new ThreadInput { Size = Marshal.SizeOf<ThreadInput>() };
            return GetGUIThreadInfo(GetWindowThreadProcessId(window, out pid), ref input) &&
                   input.Focus != IntPtr.Zero && IsChild(window, input.Focus) ? input.Focus : window;
        }

        /// <summary>The title as Windows keeps it: the program isn't asked, so one that hangs holds nobody up.</summary>
        private static string TitleOf(IntPtr window)
        {
            var title = new StringBuilder(512);
            GetWindowText(window, title, title.Capacity);
            return title.ToString().Trim();
        }

        private static bool HasTitle(IntPtr window)
        {
            return TitleOf(window).Length > 0;
        }

        /// <summary>What a window says, its title first: that is known even of a program too busy to tell the rest.</summary>
        private static string TextOf(IntPtr window)
        {
            var words = new List<string>();
            Add(TitleOf(window), words);
            if (Say(window, words)) EnumChildWindows(window, (child, _) => Say(child, words), IntPtr.Zero);
            var text = string.Join(" ", words);
            return text.Length > 600 ? text.Substring(0, 600) + "..." : text;
        }

        /// <summary>Add a window's own words; false when its program answers nothing now, and needn't be asked for more.</summary>
        private static bool Say(IntPtr window, List<string> words)
        {
            var text = new StringBuilder(512);
            IntPtr length;
            if (SendMessageTimeout(window, WmGetText, new IntPtr(text.Capacity), text, AbortIfHung, 1000, out length)
                == IntPtr.Zero) return !IsWindow(window);
            Add(text.ToString(), words);
            return true;
        }

        private static void Add(string text, List<string> words)
        {
            var said = string.Join(" ", text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            if (said.Length > 0 && !words.Contains(said)) words.Add(said);
        }

        /// <summary>Whose window it is; 0 when it is gone.</summary>
        public static int ProcessOf(int handle)
        {
            uint pid;
            GetWindowThreadProcessId(new IntPtr(handle), out pid);
            return (int)pid;
        }

        private delegate bool WindowVisitor(IntPtr window, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(WindowVisitor visit, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, WindowVisitor visit, IntPtr data);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr window, uint which);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDlgItem(IntPtr dialog, int id);

        [DllImport("user32.dll")]
        private static extern bool IsChild(IntPtr parent, IntPtr window);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr window, StringBuilder title, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowLong(IntPtr window, int which);

        /// <summary>GUITHREADINFO: what a program's thread has in hand.</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct ThreadInput
        {
            public int Size;
            public int Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetGUIThreadInfo(uint thread, ref ThreadInput input);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wide, IntPtr low);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wide, StringBuilder text,
            uint flags, uint milliseconds, out IntPtr result);
    }
}
