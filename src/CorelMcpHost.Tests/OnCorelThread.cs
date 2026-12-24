using System;
using System.Threading;
using System.Windows.Forms;
using CorelMcp.Corel;
using CorelMcp.Host;
using Xunit;
using corel = Corel.Interop.VGCore;

namespace CorelMcpHost.Tests
{
    /// <summary>The thread the calls run on, as in the server, for tests that need no CorelDRAW: one for all of them.</summary>
    public sealed class CorelThread : IDisposable
    {
        private readonly ApplicationContext _context = new ApplicationContext();
        private readonly Thread _thread;

        /// <summary>What went wrong on it outside of any call: Windows would show it in a window of its own.</summary>
        private Exception _stray;

        /// <summary>What runs around each call; a test may put its own.</summary>
        internal Func<Func<object>, object> Around = work => work();

        public CorelThread()
        {
            var ready = new ManualResetEvent(false);
            _thread = new Thread(() =>
            {
                Application.ThreadException += (_, thrown) => _stray = _stray ?? thrown.Exception;
                CorelBridge.InitializeHost(work => Around(work));
                ready.Set();
                Application.Run(_context);
            }) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            ready.WaitOne();
        }

        internal void Use(FakeCorel fake)
        {
            CorelBridge.Attach(fake.App);
            Around = work => work();
        }

        public void Dispose()
        {
            CorelBridge.Run(() => _context.ExitThread());
            _thread.Join(); // else the end of the tests aborts it among its last windows, and the whole run with it
            if (_stray != null) throw new InvalidOperationException("outside of any call: " + _stray, _stray);
        }
    }

    /// <summary>Tests that share the thread run one after another.</summary>
    [CollectionDefinition("corel thread")]
    public sealed class CorelThreadCollection : ICollectionFixture<CorelThread> { }
}
