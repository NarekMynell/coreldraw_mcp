using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using CorelMcp.Json;
using CorelMcp.Mcp;

namespace CorelMcp.Host
{
    /// <summary>What a call waits for that only a person can give.</summary>
    internal sealed class Held
    {
        /// <summary>What the caller is told.</summary>
        public string Told;

        /// <summary>
        /// For a program that called: "sign_in", Corel's account or licence as CorelDRAW starts; "question", anything else it
        /// asks then; "dialog", one in the CorelDRAW a person works in.
        /// </summary>
        public string Why;

        /// <summary>What CorelDRAW asks, in its own words.</summary>
        public string Asks;
    }

    /// <summary>
    /// Looks, while a call is under way, whether CorelDRAW waits at a dialog. In a CorelDRAW nobody sees it is closed as
    /// Cancel would, and the call's answer says so; one that won't close ends it. One that comes before that CorelDRAW
    /// answers at all (its sign-in, what became of a drawing after a crash) is a person's to answer and never closed: that
    /// CorelDRAW ends, and the caller is told. Two kinds are none: one that a person has seen, and that comes all the same
    /// at the next start (<see cref="HostSettings.Notices"/>), and Corel's word of a licence that it goes on with
    /// (<see cref="CorelPage"/>). In a CorelDRAW a person works in a dialog is theirs too, and after a while the call says
    /// what it waits for. A window that only shows how far a work is waits for nobody (<see cref="Effort"/>), and a
    /// CorelDRAW nobody sees that holds a call past its time is ended whatever it does.
    /// </summary>
    internal sealed class DialogWatch
    {
        /// <summary>How long a dialog may stand before anything is done about it.</summary>
        internal TimeSpan Unseen = TimeSpan.FromSeconds(3);
        internal TimeSpan AtStart = TimeSpan.FromSeconds(10);
        internal TimeSpan Seen = TimeSpan.FromSeconds(30);

        /// <summary>How long one may refuse to be closed.</summary>
        internal TimeSpan Stubborn = TimeSpan.FromSeconds(60);

        /// <summary>What the last dialog that was closed for nobody's eyes said, until whoever reads it sets it null.</summary>
        internal static volatile string Closed;

        private readonly CorelConnection _connection;
        private readonly HostSettings _settings;
        private IntPtr _dialog;
        private Stopwatch _stands;
        private Effort _effort;
        private Stopwatch _refuses;

        /// <summary>What was closed of the notices since the call began.</summary>
        private readonly HashSet<string> _passed = new HashSet<string>();

        public DialogWatch(CorelConnection connection, HostSettings settings)
        {
            _connection = connection;
            _settings = settings;
        }

        /// <summary>Run a tool while watching, with what happened around it added to its answer.</summary>
        public JsonRpcResponse Answer(McpProtocol protocol, JsonRpcRequest request)
        {
            Rest();
            _passed.Clear();
            var takes = Stopwatch.StartNew();
            var ended = false;
            var work = Task.Factory.StartNew(() => protocol.Handle(request), TaskCreationOptions.LongRunning);
            while (!work.Wait(500))
            {
                var held = Look();
                // The call goes on once the dialog is answered; the next one waits for it.
                if (held != null) return JsonRpcResponse.Ok(request.Id, NeedsPerson(held));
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
        private static JsonObject NeedsPerson(Held held)
        {
            return new JsonObject
            {
                ["content"] = new JsonArray { Text(held.Told) },
                ["isError"] = true,
                ["_meta"] = new JsonObject { ["kind"] = "needs_person", ["why"] = held.Why, ["asks"] = held.Asks }
            };
        }

        private static JsonObject Text(string text)
        {
            return new JsonObject { ["type"] = "text", ["text"] = text };
        }

        /// <summary>No dialog is in sight.</summary>
        private void Rest()
        {
            _dialog = IntPtr.Zero;
            _refuses = null;
        }

        /// <summary>From now on it is watched how long this one stands, and whether CorelDRAW works meanwhile.</summary>
        private void Watch(Dialog dialog)
        {
            _dialog = dialog.Handle;
            _stands = Stopwatch.StartNew();
            _effort = Effort.Of(dialog.Pid);
        }

        /// <summary>What the call is to be answered with, when only a person can let it go on; else null.</summary>
        internal Held Look()
        {
            var starting = _connection.Pid == 0;
            if (starting) _connection.Adopt();
            var dialog = _connection.Question();
            if (dialog == null)
            {
                Rest();
                return null;
            }
            if (dialog.Handle != _dialog)
            {
                Rest();
                Watch(dialog);
                return null;
            }
            if (_stands.Elapsed < (_settings.Background ? Unseen : Seen)) return null;
            var corels = starting && CorelConnection.IsCorels(dialog);
            if (corels) CorelConnection.Read(dialog);
            var said = HostSettings.Plain(dialog.Text);
            // One that comes again in the same start is a question after all.
            var passes = starting && !_passed.Contains(said);
            var notice = passes && !corels && _settings.Notices.Contains(said);
            if (_settings.Background && passes && corels && dialog.Page.WayOn != null)
            {
                _passed.Add(said);
                Notes.Add("CorelDRAW showed \"" + dialog.Text + "\" as it started. It goes on without an answer, so it was let " +
                          "go on; tell the person whose CorelDRAW it is.");
                dialog.Page.GoOn(dialog.Handle);
                Watch(dialog);
                return null;
            }
            if (_settings.Background && starting && !notice && _stands.Elapsed < AtStart) return null;
            if (!dialog.Asks && !corels && _effort != null && _effort.Goes())
            {
                _refuses = null; // it was at work since: whatever it refused was no question
                Watch(dialog);
                return null;
            }
            if (!_settings.Background)
            {
                Log.Warn("a call waits at a dialog: " + dialog.Text);
                return new Held
                {
                    Told = "CorelDRAW waits at a dialog that a person must answer: \"" + dialog.Text + "\". The call goes " +
                           "on once it is answered; tell the person, and look what was done before you try again.",
                    Why = "dialog", Asks = dialog.Text
                };
            }
            if (notice)
            {
                _passed.Add(said);
                _connection.Notices = _connection.Notices.Concat(new[] { dialog.Text }).ToArray();
                Notes.Add("CorelDRAW showed \"" + dialog.Text + "\" as it started; a person has seen that before, so it " +
                          "was closed as Cancel would.");
                NativeWindows.Dismiss(dialog);
                Watch(dialog);
                return null;
            }
            if (starting)
            {
                Rest();
                return _connection.Abandon(dialog);
            }
            if (_refuses == null) _refuses = Stopwatch.StartNew();
            else if (_refuses.Elapsed >= Stubborn)
            {
                Rest();
                _connection.EndStuck(dialog);
                return null;
            }
            Notes.Add("CorelDRAW asked \"" + dialog.Text + "\"; nobody sees it, so it was closed as Cancel would.");
            Closed = dialog.Text;
            NativeWindows.Dismiss(dialog);
            Watch(dialog);
            return null;
        }
    }
}
