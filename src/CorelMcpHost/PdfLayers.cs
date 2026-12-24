using System;
using System.Collections.Generic;
using System.Linq;

namespace CorelMcp.Host
{
    /// <summary>The layers of a file that are switched off when it is printed.</summary>
    internal sealed class PdfLayers
    {
        /// <summary>One condition made of others made of others: no program writes more.</summary>
        private const int Deepest = 16;

        private readonly PdfFile _file;
        private readonly Looking _looking;
        private readonly HashSet<PdfDict> _off = new HashSet<PdfDict>();

        /// <summary>What was found of each layer and condition: one can be a part of many others.</summary>
        private readonly Dictionary<object, bool> _on = new Dictionary<object, bool>();

        /// <summary>The names of those that hid something.</summary>
        public readonly SortedSet<string> Hidden = new SortedSet<string>();
        private readonly HashSet<PdfDict> _hid = new HashSet<PdfDict>();

        public PdfLayers(PdfFile file, Looking looking)
        {
            _file = file;
            _looking = looking;
            var about = _file.Part(_file.Part(_file.Trailer, "Root"), "OCProperties");
            var usual = _file.Part(about, "D");
            if (usual == null) return;
            var all = Layers(about, "OCGs").ToList();
            if (_file.Name(usual, "BaseState") == "OFF") _off.UnionWith(all);
            _off.ExceptWith(Layers(usual, "ON"));
            _off.UnionWith(Layers(usual, "OFF"));
            // Some are switched by what is done with the file.
            foreach (var turn in Layers(usual, "AS").Where(turn => _file.Name(turn, "Event") == "Print"))
                foreach (var layer in Layers(turn, "OCGs"))
                {
                    var state = _file.Name(_file.Part(_file.Part(layer, "Usage"), "Print"), "PrintState");
                    if (state == "OFF") _off.Add(layer);
                    else if (state == "ON") _off.Remove(layer);
                }
        }

        private IEnumerable<PdfDict> Layers(PdfDict dict, string key)
        {
            var value = _file.Get(dict, key);
            foreach (var one in value is List<object> list ? list : new List<object> { value })
            {
                _looking.GoOn();
                if (_file.Get(one) is PdfDict layer) yield return layer;
            }
        }

        /// <summary>Whether what is on that layer, or under that condition of several, isn't printed.</summary>
        public bool Hides(object layer)
        {
            return _off.Count > 0 && _file.Get(layer) is PdfDict on && !IsOn(on, 0);
        }

        /// <summary>One that is switched off had something on it.</summary>
        public void Hid(object layer)
        {
            if (!(_file.Get(layer) is PdfDict on) || !_hid.Add(on)) return;
            var of = _file.Name(on, "Type") == "OCMD" ? Layers(on, "OCGs").Where(_off.Contains) : new[] { on };
            foreach (var one in of.Take(5)) Hidden.Add(_file.Get(one, "Name") is byte[] name ? PdfFile.Said(name) : "?");
        }

        private bool IsOn(PdfDict layer, int depth)
        {
            return Once(layer, () => States(layer, depth));
        }

        private bool Once(object said, Func<bool> look)
        {
            return _on.TryGetValue(said, out var on) ? on : _on[said] = look();
        }

        private bool States(PdfDict layer, int depth)
        {
            if (_file.Name(layer, "Type") != "OCMD") return !_off.Contains(layer);
            if (_file.Get(layer, "VE") is List<object> said) return Holds(said, depth);
            var states = Layers(layer, "OCGs").Select(one => !_off.Contains(one)).ToList();
            if (states.Count == 0) return true;
            switch (_file.Name(layer, "P"))
            {
                case "AllOn": return states.All(on => on);
                case "AnyOff": return states.Any(on => !on);
                case "AllOff": return states.All(on => !on);
                default: return states.Any(on => on);
            }
        }

        /// <summary>And, Or, Not of layers and of more of these.</summary>
        private bool Holds(List<object> said, int depth)
        {
            return depth > Deepest || said.Count < 2 || Once(said, () => Comes(said, depth));
        }

        private bool Comes(List<object> said, int depth)
        {
            _looking.GoOn(said.Count);
            var parts = said.Skip(1).Select(_file.Get)
                .Select(one => one is List<object> more ? Holds(more, depth + 1) : !(one is PdfDict layer) || IsOn(layer, depth + 1));
            switch ((_file.Get(said[0]) as PdfName)?.Text)
            {
                case "And": return parts.All(on => on);
                case "Not": return !parts.First();
                default: return parts.Any(on => on);
            }
        }
    }
}
