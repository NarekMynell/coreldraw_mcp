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

        /// <summary>Its title, its words and its buttons, in one line.</summary>
        public string Text;
    }

    /// <summary>The windows of a program on this process's desktop, asked of Windows and not of the program.</summary>
    internal static class NativeWindows
    {
        private const uint Owner = 4;
        private const uint WmClose = 0x0010;
        private const uint WmCommand = 0x0111;
        private const uint WmGetText = 0x000D;
        private const uint AbortIfHung = 0x0002;

        /// <summary>The answers tried on a message box that has no Cancel: No, OK, Ignore, Abort.</summary>
        private static readonly int[] Answers = { 7, 1, 5, 3 };

        /// <summary>The dialog the program waits at, the innermost if there are several; null when there is none.</summary>
        public static Dialog DialogOf(int pid)
        {
            Dialog found = null;
            EnumWindows((window, _) =>
            {
                uint owner;
                GetWindowThreadProcessId(window, out owner);
                if (owner != (uint)pid || !IsWindowVisible(window) || !IsWindowEnabled(window)) return true;
                if (!IsDialog(window)) return true;
                found = new Dialog { Handle = window, Text = TextOf(window) };
                return false; // the windows come from the top down
            }, IntPtr.Zero);
            return found;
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
        /// Windows' own dialog class, or a window that has disabled the one it belongs to, as every modal one does.
        /// </summary>
        private static bool IsDialog(IntPtr window)
        {
            var parent = GetWindow(window, Owner);
            if (parent != IntPtr.Zero && IsWindowVisible(parent) && !IsWindowEnabled(parent)) return true;
            var name = new StringBuilder(64);
            GetClassName(window, name, name.Capacity);
            return name.ToString() == "#32770";
        }

        /// <summary>Close it as Cancel does; a message box that has none gets its most careful answer.</summary>
        public static void Dismiss(Dialog dialog)
        {
            PostMessage(dialog.Handle, WmClose, IntPtr.Zero, IntPtr.Zero);
            for (var i = 0; i < 10; i++)
            {
                System.Threading.Thread.Sleep(50);
                if (!IsWindow(dialog.Handle)) return;
            }
            foreach (var answer in Answers)
            {
                if (GetDlgItem(dialog.Handle, answer) == IntPtr.Zero) continue;
                PostMessage(dialog.Handle, WmCommand, new IntPtr(answer), IntPtr.Zero);
                return;
            }
        }

        private static string TextOf(IntPtr window)
        {
            var words = new List<string>();
            Say(window, words);
            EnumChildWindows(window, (child, _) => { Say(child, words); return true; }, IntPtr.Zero);
            var text = string.Join(" ", words);
            return text.Length > 600 ? text.Substring(0, 600) + "..." : text;
        }

        private static void Say(IntPtr window, List<string> words)
        {
            var text = new StringBuilder(512);
            IntPtr length;
            // A program that hangs doesn't answer: never wait for it.
            if (SendMessageTimeout(window, WmGetText, new IntPtr(text.Capacity), text, AbortIfHung, 200, out length)
                == IntPtr.Zero) return;
            var said = string.Join(" ", text.ToString().Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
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

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessage(IntPtr window, uint message, IntPtr wide, IntPtr low);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wide, StringBuilder text,
            uint flags, uint milliseconds, out IntPtr result);
    }
}
