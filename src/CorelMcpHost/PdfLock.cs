using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;

namespace CorelMcp.Host
{
    /// <summary>
    /// The lock a PDF may have on its texts and its streams (ISO 32000-2, 7.6). As a rule it asks for no password: it only tells
    /// programs what may be done with the file, and what opens it follows from the file itself.
    /// </summary>
    internal sealed class PdfLock
    {
        /// <summary>What a password is filled up with: all there is of one that is empty.</summary>
        private static readonly byte[] Filling =
        {
            0x28, 0xbf, 0x4e, 0x5e, 0x4e, 0x75, 0x8a, 0x41, 0x64, 0x00, 0x4e, 0x56, 0xff, 0xfa, 0x01, 0x08,
            0x2e, 0x2e, 0x00, 0xb6, 0xd0, 0x68, 0x3e, 0x80, 0x2f, 0x0c, 0xa9, 0xfe, 0x64, 0x53, 0x69, 0x7a
        };

        private static readonly byte[] None = new byte[0];

        private enum Way
        {
            Open, Rc4, Aes, LongAes
        }

        private readonly PdfFile _file;
        private readonly Looking _looking;
        private readonly PdfDict _ways;
        private readonly byte[] _key;
        private readonly Way _texts, _streams;
        private readonly bool _isMetadataOpen;

        /// <summary>It may be printed; as finely as it is.</summary>
        public readonly bool Prints, PrintsFinely;

        private PdfLock(PdfFile file, PdfDict said, byte[] id, Looking looking)
        {
            _file = file;
            _looking = looking;
            int version = (int)file.Number(said, "V", 0), revision = (int)file.Number(said, "R", 0);
            if (file.Name(said, "Filter") != "Standard" || version < 1 || version == 3 || version > 5 || version == 5 != revision > 4) return;
            var allows = unchecked((int)(long)file.Number(said, "P", 0));
            Prints = (allows & 4) != 0;
            PrintsFinely = Prints && (revision < 3 || (allows & 2048) != 0);
            _isMetadataOpen = version > 3 && file.Get(said, "EncryptMetadata") is false;
            (_texts, _streams) = (Way.Rc4, Way.Rc4);
            if (version > 3)
            {
                _ways = file.Part(said, "CF");
                if (!(Of(file.Name(said, "StrF")) is Way texts) || !(Of(file.Name(said, "StmF")) is Way streams)) return;
                (_texts, _streams) = (texts, streams);
            }
            byte[] Bytes(string key, int count) => file.Get(said, key) is byte[] bytes && bytes.Length >= count ? bytes : null;
            byte[] user = Bytes("U", revision < 5 ? 16 : 48), owner = Bytes("O", 32), packed = Bytes("UE", 32);
            if (user != null && owner != null && revision < 5)
                _key = Short(user, owner.Take(32), allows, id, revision, version == 1 ? 5 : Length(said));
            else if (user != null && packed != null && revision > 4) _key = Long(user, packed, revision);
            // The standard has 16 bytes for this version. Of a file with fewer Acrobat makes them up with noughts.
            if (version == 4 && _key != null) Array.Resize(ref _key, 16);
            // A password only for what is attached to it is none for its pages.
            if (_texts == Way.Open && _streams == Way.Open) _key = _key ?? None;
        }

        /// <summary>What opens it; null when a password does, or something that isn't known here.</summary>
        public static PdfLock Of(PdfFile file, PdfDict said, byte[] id, Looking looking)
        {
            var one = new PdfLock(file, said, id, looking);
            return one._key == null ? null : one;
        }

        /// <summary>What opens the texts of an object; null: they are open.</summary>
        public Func<byte[], byte[]> Texts(int number, int later)
        {
            if (_texts == Way.Open) return null;
            Func<byte[], byte[]> opens = null; // most objects have no text, and need no key
            return text => (opens = opens ?? By(_texts, number, later))(text);
        }

        /// <summary>What opens a stream, which may say itself how it is locked; null: it is open.</summary>
        public Func<byte[], byte[]> Stream(PdfDict dict, int number, int later)
        {
            var type = _file.Name(dict, "Type");
            if (type == "XRef" || type == "Metadata" && _isMetadataOpen) return null;
            var (first, how) = _file.Filters(dict).FirstOrDefault();
            return By(first == "Crypt" ? Of(_file.Name(how, "Name")) ?? Way.Open : _streams, number, later);
        }

        /// <summary>One of the ways that are named in the file, or none; null: it isn't known.</summary>
        private Way? Of(string name)
        {
            if (name == null || name == "Identity") return Way.Open;
            switch (_file.Name(_file.Part(_ways, name), "CFM"))
            {
                case "None":
                    return Way.Open;
                case "V2":
                    return Way.Rc4;
                case "AESV2":
                    return Way.Aes;
                case "AESV3":
                    return Way.LongAes;
                default:
                    return null;
            }
        }

        private Func<byte[], byte[]> By(Way way, int number, int later)
        {
            if (way == Way.Open || _key.Length == 0) return null; // what only a password opens reads as damaged
            if (way == Way.LongAes) return data => Aes(_key, data);
            // Every object has a key of its own, made of the file's and its number.
            var more = new[] { (byte)number, (byte)(number >> 8), (byte)(number >> 16), (byte)later, (byte)(later >> 8) };
            var key = Md5(_key, more, way == Way.Aes ? new byte[] { 0x73, 0x41, 0x6c, 0x54 } : None).Take(Math.Min(16, _key.Length + 5)).ToArray();
            return way == Way.Aes ? data => Aes(key, data) : (Func<byte[], byte[]>)(data => Rc4(key, data));
        }

        // ------------------------------------------------------------ the key

        /// <summary>How many bytes the key has: said in bits, by some programs in bytes.</summary>
        private int Length(PdfDict said)
        {
            var bits = _file.Number(said, "Length", 0);
            if (bits == 0) bits = _ways == null ? 40 : _file.Number(_file.Part(_ways, _file.Name(said, "StmF") ?? ""), "Length", 128);
            if (bits < 40) bits *= 8;
            return Math.Max(5, Math.Min(16, (int)bits / 8));
        }

        /// <summary>Up to 128 bits, held to what the file says of the password; null: it isn't the empty one.</summary>
        private byte[] Short(byte[] user, IEnumerable<byte> owner, int allows, byte[] id, int revision, int length)
        {
            var key = Md5(Filling, owner.ToArray(), BitConverter.GetBytes(allows), id, revision > 3 && _isMetadataOpen ? BitConverter.GetBytes(-1) : None);
            for (var i = 0; i < 50 && revision > 2; i++) key = Md5(key.Take(length).ToArray());
            key = key.Take(length).ToArray();
            var said = revision > 2 ? Md5(Filling, id) : Filling;
            for (var i = 0; i < (revision > 2 ? 20 : 1); i++) said = Rc4(key.Select(one => (byte)(one ^ i)).ToArray(), said);
            return said.Take(16).SequenceEqual(user.Take(16)) ? key : null;
        }

        /// <summary>256 bits, packed in the file by what the password gives with 8 bytes that stand beside it.</summary>
        private byte[] Long(byte[] user, byte[] packed, int revision)
        {
            byte[] Made(int at) => Hashed(user.Skip(at).Take(8).ToArray(), revision);
            return Made(32).SequenceEqual(user.Take(32)) ? Aes(Made(40), new byte[16].Concat(packed.Take(32)).ToArray(), false) : null;
        }

        /// <summary>The standard's own hash, 2.B, for an empty password; the version before it had but the first step.</summary>
        private static byte[] Hashed(byte[] salt, int revision)
        {
            byte[] By(HashAlgorithm how, byte[] data)
            {
                using (how) return how.ComputeHash(data);
            }
            var key = By(SHA256.Create(), salt);
            if (revision < 6) return key;
            byte last = 0;
            for (var i = 0; i < 64 || last > i - 32; i++)
            {
                using (var aes = System.Security.Cryptography.Aes.Create())
                {
                    (aes.Mode, aes.Padding, aes.Key, aes.IV) = (CipherMode.CBC, PaddingMode.None, key.Take(16).ToArray(), key.Skip(16).Take(16).ToArray());
                    var many = Enumerable.Repeat(key, 64).SelectMany(one => one).ToArray();
                    using (var way = aes.CreateEncryptor()) many = way.TransformFinalBlock(many, 0, many.Length);
                    last = many[many.Length - 1];
                    var which = many.Take(16).Sum(one => one) % 3;
                    key = By(which == 0 ? SHA256.Create() : which == 1 ? (HashAlgorithm)SHA384.Create() : SHA512.Create(), many);
                }
            }
            return key.Take(32).ToArray();
        }

        private static byte[] Md5(params byte[][] parts)
        {
            using (var how = MD5.Create()) return how.ComputeHash(parts.SelectMany(part => part).ToArray());
        }

        // ------------------------------------------------------------ the ways

        private byte[] Rc4(byte[] key, byte[] data)
        {
            if (data.Length == 0) return data;
            _looking.Room(data.Length);
            var row = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            for (int i = 0, j = 0; i < 256; i++)
            {
                j = (j + row[i] + key[i % key.Length]) & 255;
                (row[i], row[j]) = (row[j], row[i]);
            }
            var open = new byte[data.Length];
            for (int at = 0, i = 0, j = 0; at < data.Length; at++)
            {
                if ((at & 4095) == 0) _looking.GoOn(16);
                i = (i + 1) & 255;
                j = (j + row[i]) & 255;
                (row[i], row[j]) = (row[j], row[i]);
                open[at] = (byte)(data[at] ^ row[(row[i] + row[j]) & 255]);
            }
            return open;
        }

        /// <summary>The first 16 bytes begin it, and the last says how many were added to fill it up.</summary>
        private byte[] Aes(byte[] key, byte[] data, bool isFilled = true)
        {
            var length = (data.Length - 16) & ~15;
            if (length <= 0) return None;
            _looking.Room(length);
            using (var aes = System.Security.Cryptography.Aes.Create())
            {
                (aes.Mode, aes.Padding, aes.Key, aes.IV) = (CipherMode.CBC, PaddingMode.None, key, data.Take(16).ToArray());
                using (var way = aes.CreateDecryptor())
                {
                    var open = way.TransformFinalBlock(data, 16, length);
                    var added = open[length - 1];
                    if (isFilled && added > 0 && added <= 16) Array.Resize(ref open, length - added);
                    return open;
                }
            }
        }
    }
}
