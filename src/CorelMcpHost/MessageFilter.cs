using System;
using System.Runtime.InteropServices;

namespace CorelMcp.Host
{
    /// <summary>
    /// CorelDRAW refuses calls while it is busy (a dialog, a drag, a long redraw). COM asks this filter what to do
    /// then: try again for a while, so a call made at a bad moment succeeds instead of failing.
    /// </summary>
    internal sealed class MessageFilter : MessageFilter.IOleMessageFilter
    {
        /// <summary>How long a refused call is tried again.</summary>
        internal static TimeSpan Patience = TimeSpan.FromSeconds(60);

        private const int Handled = 0;
        private const int Rejected = 1;
        private const int RetryLater = 2;
        private const int GiveUp = -1;
        private const int WaitAndDispatch = 2;

        /// <summary>Watch over the calls of the thread this is called on (it must be an STA).</summary>
        public static void Register()
        {
            IOleMessageFilter before;
            CoRegisterMessageFilter(new MessageFilter(), out before);
        }

        int IOleMessageFilter.HandleInComingCall(int type, IntPtr caller, int ticks, IntPtr info)
        {
            return Handled;
        }

        int IOleMessageFilter.RetryRejectedCall(IntPtr callee, int ticks, int reason)
        {
            return Wait(ticks, reason);
        }

        int IOleMessageFilter.MessagePending(IntPtr callee, int ticks, int type)
        {
            return WaitAndDispatch;
        }

        /// <summary>Milliseconds until the next try (at least 100: fewer means at once), or to give up.</summary>
        internal static int Wait(int ticks, int reason)
        {
            var busy = reason == Rejected || reason == RetryLater;
            if (!busy || ticks < 0 || ticks > Patience.TotalMilliseconds) return GiveUp;
            return ticks < 2000 ? 100 : 500;
        }

        [DllImport("ole32.dll")]
        private static extern int CoRegisterMessageFilter(IOleMessageFilter filter, out IOleMessageFilter before);

        [ComImport, Guid("00000016-0000-0000-C000-000000000046"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IOleMessageFilter
        {
            [PreserveSig]
            int HandleInComingCall(int type, IntPtr caller, int ticks, IntPtr info);

            [PreserveSig]
            int RetryRejectedCall(IntPtr callee, int ticks, int reason);

            [PreserveSig]
            int MessagePending(IntPtr callee, int ticks, int type);
        }
    }
}
