using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace CorelMcp.Host
{
    /// <summary>
    /// The page in the window Corel shows as CorelDRAW starts. Its sign-in, its terms, a licence that has ended and mere word
    /// of one (a subscription that ends soon, a sign-in or an activation that may wait) come in windows of one class and
    /// title; only the page tells them apart.
    /// </summary>
    internal sealed class CorelPage
    {
        /// <summary>How long CorelDRAW may take to offer its page, and then to tell of it.</summary>
        internal static TimeSpan Patience = TimeSpan.FromSeconds(3);

        /// <summary>The name Corel's list has for the pages of a sign-in that may wait.</summary>
        private const string SignIn = "subscription_welcome_page";

        /// <summary>
        /// The buttons of such a sign-in: Skip, and Continue where there is no connection. On another page they may stand for
        /// a yes, as "Agree" under Corel's terms does, which lets CorelDRAW go on too: that is a person's to press.
        /// </summary>
        private static readonly string[] Waits = { "pcubtnskip", "pcubtncont" };

        /// <summary>The buttons under word of the days a licence has left: Close, Activate later.</summary>
        private static readonly string[] Lasts = { "pcubtnclose", "pcubtnactivatelater" };

        /// <summary>What the page says, as far as it is a file of Corel's here and not a page of the web.</summary>
        public string Words = "";

        /// <summary>
        /// The button by which CorelDRAW goes on as before, with nothing signed, bought or agreed to; null when there is
        /// none. Close is one only while the licence has days left: CorelDRAW opens without them too, but saves and exports
        /// nothing.
        /// </summary>
        public string WayOn;

        /// <summary>The page in this window; one that says nothing when it can't be read.</summary>
        public static CorelPage In(IntPtr window)
        {
            return Ask(window, Read) ?? new CorelPage();
        }

        /// <summary>
        /// Press the way on, if the page still shows what was read of it: one that has changed since, and one that tells of
        /// itself only when nobody waits for it any more, is left alone.
        /// </summary>
        public void GoOn(IntPtr window)
        {
            var pressed = 0;
            Ask(window, container =>
            {
                var now = Read(container);
                if (now.WayOn == WayOn && now.Words == Words && Interlocked.CompareExchange(ref pressed, 1, 0) == 0)
                    Press(container, WayOn);
                return now;
            });
            Interlocked.CompareExchange(ref pressed, 2, 0);
        }

        private static CorelPage Read(object container)
        {
            var page = new CorelPage();
            var frame = Element(container, "Content");
            if (frame == null || !Regex.IsMatch(Text(container, "URL"), @"[\\/]Workflow[\\/]container\.htm$",
                    RegexOptions.IgnoreCase)) return page;
            page.WayOn = WaysOn(Listed(Text(frame, "src"))).FirstOrDefault(id => LeadsOn(Element(container, id)));
            try
            {
                page.Words = Said(Get(frame, "contentDocument"));
            }
            catch (Exception ex) when (ex is COMException || ex is TargetInvocationException || ex is UnauthorizedAccessException)
            {
                Log.Warn("Corel's page is not to be read: " + ex.GetBaseException().Message); // it is another site's
            }
            return page;
        }

        /// <summary>Whether a button is in sight and lets CorelDRAW go on.</summary>
        private static bool LeadsOn(object button)
        {
            return button != null && Convert.ToInt32(Get(button, "offsetWidth")) > 0 &&
                   !Convert.ToBoolean(Get(button, "disabled")) &&
                   Text(button, "outerHTML").IndexOf("pcucmd://continue", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// The buttons that would let CorelDRAW go on from a page, by what Corel's list says of it: its name, and that it is
        /// shown only while the licence has days left. None from any other, one the list doesn't know among them.
        /// </summary>
        private static string[] WaysOn(XmlElement listed)
        {
            if (listed == null) return new string[0];
            if (listed.Attributes.OfType<XmlAttribute>().Any(one => one.LocalName == "name" && one.Value == SignIn)) return Waits;
            var least = Regex.Match(listed.GetAttribute("visibility"), @"@trialdaysleft\s*\)?\s*>(=?)\s*(-?\d+)");
            return least.Success && int.Parse(least.Groups[2].Value) + (least.Groups[1].Length == 0 ? 1 : 0) > 0
                ? Lasts : new string[0];
        }

        /// <summary>What Corel's list of its pages, a file beside them, says of this one; null when it doesn't have it.</summary>
        private static XmlElement Listed(string source)
        {
            var body = new Uri(source.Split('?')[0]).LocalPath;
            var pages = Path.GetDirectoryName(Path.GetDirectoryName(body));
            var list = new XmlDocument { XmlResolver = null };
            try
            {
                using (var reader = XmlReader.Create(Path.Combine(pages, "WorkflowMessages.xml"),
                           new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null })) list.Load(reader);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException)
            {
                Log.Warn("Corel's list of its pages is not to be read: " + ex.Message);
                return null;
            }
            var id = Path.GetFileName(Path.GetDirectoryName(body));
            return list.GetElementsByTagName("*").OfType<XmlElement>()
                .FirstOrDefault(one => one.LocalName == "workflowmessage" && one.GetAttribute("id") == id);
        }

        /// <summary>The headings and paragraphs in sight.</summary>
        private static string Said(object document)
        {
            var said = new List<string>();
            foreach (var tag in new[] { "h1", "h2", "p" })
            {
                var all = Call(document, "getElementsByTagName", tag);
                var count = Math.Min(Convert.ToInt32(Get(all, "length")), 20);
                for (var i = 0; i < count; i++)
                {
                    var one = Call(all, "item", i);
                    if (Convert.ToInt32(Get(one, "offsetHeight")) <= 0) continue;
                    var words = Regex.Replace(Text(one, "innerText"), @"\s+", " ").Trim();
                    if (words.Length > 0 && !said.Contains(words)) said.Add(words);
                }
            }
            return string.Join(" ", said);
        }

        /// <summary>
        /// What this gives of the page in a window; null when it gives nothing. All but the first question to the window is
        /// asked on a thread of its own, whose the page is then: a CorelDRAW that hangs meanwhile holds nobody up.
        /// </summary>
        internal static T Ask<T>(IntPtr window, Func<object, T> ask) where T : class
        {
            try
            {
                var offered = Offered(window);
                var asked = Task.Run(() => ask(Document(offered)));
                if (asked.Wait(Patience)) return asked.Result;
                Log.Warn("Corel's window did not tell of its page in time.");
            }
            catch (Exception ex)
            {
                Log.Warn("Corel's window gave no page: " + ex.GetBaseException().Message);
            }
            return null;
        }

        internal static object Press(object document, string id)
        {
            return Call(Element(document, id), "click");
        }

        private static object Element(object document, string id)
        {
            return Call(document, "getElementById", id);
        }

        private static string Text(object of, string name)
        {
            return Get(of, name) as string ?? "";
        }

        /// <summary>A property of something on the page.</summary>
        private static object Get(object of, string name)
        {
            return Given(of.GetType().InvokeMember(name, BindingFlags.GetProperty, null, of, null));
        }

        /// <summary>
        /// What a method of it gives. It has to be asked for as one: as a property a page gives the method, and does nothing.
        /// </summary>
        private static object Call(object of, string name, params object[] with)
        {
            return Given(of.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, of, with));
        }

        private static object Given(object given)
        {
            return given is DBNull ? null : given;
        }

        /// <summary>What the browser in the window offers other programs its page by.</summary>
        private static IntPtr Offered(IntPtr window)
        {
            var browser = NativeWindows.Within(window, "Internet Explorer_Server");
            IntPtr offered;
            if (browser == IntPtr.Zero || SendMessageTimeout(browser, RegisterWindowMessage("WM_HTML_GETOBJECT"), IntPtr.Zero,
                    IntPtr.Zero, 2, (uint)Patience.TotalMilliseconds, out offered) == IntPtr.Zero || offered == IntPtr.Zero)
                throw new InvalidOperationException("there is no page in it");
            return offered;
        }

        private static object Document(IntPtr offered)
        {
            var dispatch = new Guid("00020400-0000-0000-C000-000000000046");
            object document;
            Marshal.ThrowExceptionForHR(ObjectFromLresult(offered, ref dispatch, IntPtr.Zero, out document));
            return document;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessage(string name);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
        private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wide, IntPtr low, uint flags,
            uint milliseconds, out IntPtr result);

        [DllImport("oleacc.dll")]
        private static extern int ObjectFromLresult(IntPtr offered, ref Guid kind, IntPtr wide,
            [MarshalAs(UnmanagedType.IDispatch)] out object document);
    }
}
