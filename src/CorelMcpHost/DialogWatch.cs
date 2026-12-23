using System;
using System.Diagnostics;
using System.Threading.Tasks;
using CorelMcp.Json;
using CorelMcp.Mcp;

namespace CorelMcp.Host
{
    /// <summary>
    /// Looks, while a call is under way, whether CorelDRAW waits at a dialog. In a CorelDRAW nobody sees it is closed as
    /// Cancel would, and the call's answer says so; one that comes before that CorelDRAW answers at all (its sign-in, a
    /// licence that ran out) ends it, for closed it would end it anyway; and one that holds a call past its time is ended
    /// too. In one a person works in a dialog is theirs to answer, and after a while the call says what it waits for.
    /// </summary>
    internal sealed class DialogWatch
    {
        /// <summary>How long a dialog may stand before anything is done about it.</summary>
        internal TimeSpan Unseen = TimeSpan.FromSeconds(3);
        internal TimeSpan AtStart = TimeSpan.FromSeconds(10);
        internal TimeSpan Seen = TimeSpan.FromSeconds(30);

        /// <summary>What the last dialog that was closed for nobody's eyes said, until whoever reads it sets it null.</summary>
        internal static volatile string Closed;

        private readonly CorelConnection _connection;
        private readonly HostSettings _settings;
        private readonly Stopwatch _stands = new Stopwatch();
        private IntPtr _dialog;

        public DialogWatch(CorelConnection connection, HostSettings settings)
        {
            _connection = connection;
            _settings = settings;
        }

        /// <summary>Run a tool while watching, with what happened around it added to its answer.</summary>
        public JsonRpcResponse Answer(McpProtocol protocol, JsonRpcRequest request)
        {
            Begin();
            var takes = Stopwatch.StartNew();
            var ended = false;
            var work = Task.Factory.StartNew(() => protocol.Handle(request), TaskCreationOptions.LongRunning);
            while (!work.Wait(500))
            {
                var dialog = Look();
                // The call goes on once the dialog is answered; the next one waits for it.
                if (dialog != null) return JsonRpcResponse.Ok(request.Id, NeedsPerson(dialog));
                if (ended || !_settings.Background || takes.Elapsed < _settings.Timeout) continue;
                ended = true;
                _connection.EndHung();
            }
            var response = work.Result;
            var result = response.Result as JsonObject;
            var content = result == null ? null : result["content"] as JsonArray;
            if (content != null)
                foreach (var note in Notes.Take()) content.Add(Text("(" + note + ")"));
            return response;
        }

        /// <summary>A failure only a person can help; a program that called reads that from its <c>_meta</c>.</summary>
        private static JsonObject NeedsPerson(string text)
        {
            return new JsonObject
            {
                ["content"] = new JsonArray { Text(text) },
                ["isError"] = true,
                ["_meta"] = new JsonObject { ["kind"] = "needs_person" }
            };
        }

        private static JsonObject Text(string text)
        {
            return new JsonObject { ["type"] = "text", ["text"] = text };
        }

        private void Begin()
        {
            _dialog = IntPtr.Zero;
            _stands.Reset();
        }

        /// <summary>What the call is to be answered with, when only a person can let it go on; else null.</summary>
        internal string Look()
        {
            var pid = _connection.Pid;
            if (pid == 0) _connection.Adopt();
            var dialog = pid != 0 ? NativeWindows.DialogOf(pid) : CorelConnection.DialogAtStart();
            if (dialog == null)
            {
                Begin();
                return null;
            }
            if (dialog.Handle != _dialog)
            {
                _dialog = dialog.Handle;
                _stands.Restart();
                return null;
            }
            if (_stands.Elapsed < (!_settings.Background ? Seen : pid == 0 ? AtStart : Unseen)) return null;
            if (_settings.Background)
            {
                Begin();
                if (pid == 0) return _connection.Abandon(dialog);
                Notes.Add("CorelDRAW asked \"" + dialog.Text + "\"; nobody sees it, so it was closed as Cancel would.");
                Closed = dialog.Text;
                NativeWindows.Dismiss(dialog);
                return null;
            }
            Log.Warn("a call waits at a dialog: " + dialog.Text);
            return "CorelDRAW waits at a dialog that a person must answer: \"" + dialog.Text + "\". The call goes on " +
                   "once it is answered; tell the person, and look what was done before you try again.";
        }
    }
}
