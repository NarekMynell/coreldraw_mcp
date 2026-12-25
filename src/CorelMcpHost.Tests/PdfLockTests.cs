using System;
using System.Collections.Generic;
using System.Linq;
using CorelMcp.Json;
using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What a lock without a password leaves to be read, which is all of it.</summary>
    public sealed class PdfLockTests : PdfTests
    {
        private const string Guarded = "it opens, but a password guards it against changes, and some programs of a shop refuse such a file: better without one";
        private const string NoRoom = "it is locked, though without a password to open it, which PDF/X-4 has no room for";
        private const string Shut = "a password locks it: what is on its pages can't be read, and a shop can't use it";
        private const string Coarse = "a password keeps it from being printed as finely as it is: export it without one";
        private const string Unprinted = "a password keeps it from being printed: export it without one";
        private const string Searched = "its table of contents is broken, which some programs put right and others don't. Export it anew";

        private static byte[] Of(string way)
        {
            return Convert.FromBase64String(PdfLockFiles.All[way]);
        }

        /// <summary>All that is said of it but for what is wrong, and that.</summary>
        private (string rest, string problems) Said(byte[] file)
        {
            var said = Look(file);
            var problems = All(said);
            foreach (var key in new[] { "problems", "clean" }) said.Remove(key);
            return (said.ToString(), problems);
        }

        [Theory]
        [InlineData("Standard 2", NoRoom)]
        [InlineData("Standard 3", NoRoom)]
        [InlineData("V2", Coarse + " | " + NoRoom)]
        [InlineData("AESV2", NoRoom)]
        [InlineData("AESV3 5", Unprinted + " | " + NoRoom)]
        [InlineData("AESV3 6", NoRoom)]
        public void What_opens_without_a_password_is_read_as_if_it_were_open(string way, string problems)
        {
            var (open, none) = Said(Of("open"));
            Assert.Contains("PDF/X-4", open);
            Assert.Equal((open, "", problems), (Said(Of(way)).rest, none, Said(Of(way)).problems));

            // The same when its table of contents is no good, whatever is packed in what.
            var broken = Of(way);
            var at = Enumerable.Range(0, broken.Length).Last(i => broken[i] == 's' && broken[i + 1] == 't' && broken[i + 2] == 'a');
            broken[at + "startxref\n".Length] = (byte)'x';
            Assert.Equal((open, Searched + " | " + problems), Said(broken));
        }

        [Fact]
        public void What_a_password_shuts_stays_shut()
        {
            Assert.Equal(Shut, All(Look(Of("shut"))));
        }

        // Of a lock whose key has 5 bytes, though its version has 16: what a hash of "owner" made, what is kept of the user's
        // password, which is empty, and what the file is told by.
        private const string Owner = "/O <4c1029697ee358715d3a14a2add817c4b01651440de808371f78165ac90dc581> ";
        private const string User = "/U <511aa231c74a8c2a05d5a4e3c2d3d80600000000000000000000000000000000> ", Name = "/ID [<b80bb7740288fda1f201890375a60c8f>] ";
        private const string Ways = "/CF << /StdCF << /CFM /V2 /Length 5 >> /Not << /CFM /None >> >> /StmF /StdCF /StrF /StdCF ";
        private const string Locks = "/Filter /Standard /V 4 /R 4 /Length 40 /P -44 /EncryptMetadata false " + Owner + User;

        /// <summary>A page whose drawing is `0 1 1 0 k 10 10 20 20 re f`, locked, unless another is given.</summary>
        private static PdfMade Made(string lock_, string how = "", string drawing = null)
        {
            var made = new PdfMade { Trailer = "/Encrypt << " + lock_ + " >> " + Name };
            made.Add("<< /Pages 2 0 R /Metadata 5 0 R /OutputIntents [<< /S /GTS_PDFX /DestOutputProfile 6 0 R >>] >>");
            made.Add("<< /Kids [3 0 R] >>");
            made.Add("<< /MediaBox [0 0 60 40] /TrimBox [0 0 60 40] /Contents 4 0 R >>");
            const string locked = "bbeac90058b25df1ecd8631838c71d076388fa1328501448b10e";
            made.Stream(how, drawing != null ? PdfMade.Latin(drawing) : Enumerable.Range(0, 26).Select(i => Convert.ToByte(locked.Substring(2 * i, 2), 16)).ToArray());
            made.Stream("/Type /Metadata", "<pdfx:GTS_PDFXVersion>PDF/X-4</pdfx:GTS_PDFXVersion>");
            made.Stream("/N 4 /Filter /Crypt", "a profile");
            return made;
        }

        [Fact]
        public void A_key_too_short_for_its_version_is_made_up_as_Acrobat_does()
        {
            var said = Look(Made(Locks + Ways));
            Assert.Equal(("cmyk 1", "PDF/X-4", NoRoom), (Inks(said), said["standard"].AsString(), All(said))); // what it says of itself is open
            said = Look(Made(Locks.Replace("/Length 40", "") + Ways)); // the length is said in bytes, and only there
            Assert.Equal(("cmyk 1", NoRoom), (Inks(said), All(said)));
        }

        [Theory]
        [InlineData("/Filter /Crypt")] // by none, when none is named
        [InlineData("/Filter [/Crypt] /DecodeParms [<< /Name /Identity >>]")]
        [InlineData("/Filter /Crypt /DecodeParms << /Name /Not >>")]
        public void A_part_of_it_may_be_left_open(string how)
        {
            var said = Look(Made(Locks + Ways, how, "0 1 1 0 k 10 10 20 20 re f"));
            Assert.Equal(("cmyk 1", NoRoom), (Inks(said), All(said)));
        }

        [Fact]
        public void A_part_may_say_itself_how_it_is_locked()
        {
            var said = Look(Made(Locks + Ways.Replace("/StmF /StdCF", "/StmF /Identity"), "/Filter /Crypt /DecodeParms << /Name /StdCF >>"));
            Assert.Equal(("cmyk 1", NoRoom), (Inks(said), All(said)));
        }

        [Theory]
        [InlineData("/Filter /Standard /V 4 /R 4 /P -44 " + Owner + "/U <00112233445566778899aabbccddeeff> ")] // only what is attached is shut
        [InlineData("/Filter /Standard /V 5 /R 6 /P -44 ")]
        public void A_lock_on_none_of_its_pages_is_none_for_them(string shut)
        {
            const string drawing = "0 1 1 0 k 10 10 20 20 re f", way = "/CF << /StdCF << /CFM /AESV2 >> >> /EFF /StdCF";
            var said = Look(Made(shut + way, drawing: drawing));
            Assert.Equal(("cmyk 1", NoRoom), (Inks(said), All(said)));
            // A part that says it is locked by it can't be read.
            Assert.Contains("it is broken", All(Look(Made(shut + way, "/Filter [/Crypt /FlateDecode] /DecodeParms [<< /Name /StdCF >>]", drawing))));
        }

        [Theory]
        [InlineData("/Filter /Other.Lock /V 4 /R 4 " + Owner + User + Ways)]
        [InlineData("/Filter /Standard /V 3 /R 3 /P -44 " + Owner + User)]
        [InlineData("/Filter /Standard /V 9 /R 9 /P -44 " + Owner + User)]
        [InlineData("/Filter /Standard /V 4 /R 4 /P -40 /EncryptMetadata false " + Owner + User + Ways)] // the key is made of what it allows too
        [InlineData("/Filter /Standard /V 4 /R 4 /P -44 " + Owner + User + Ways)] // and of whether its metadata are open
        [InlineData("/Filter /Standard /V 4 /R 4 /P -44 /EncryptMetadata false " + User + Ways)]
        [InlineData("/Filter /Standard /V 4 /R 4 /P -44 /EncryptMetadata false " + Owner + "/U <511a> " + Ways)]
        [InlineData("/Filter /Standard /V 4 /R 4 /P -44 /EncryptMetadata false " + Owner + User + "/CF << /StdCF << /CFM /New >> >> /StmF /StdCF")]
        [InlineData("/Filter /Standard /V 5 /R 6 /P -44 " + Owner + User + "/CF << /StdCF << /CFM /AESV3 >> >> /StmF /StdCF")]
        [InlineData("/Filter /Standard /V 5 /R 4 /Length 40 /P -44 /EncryptMetadata false " + Owner + User + "/CF << /StdCF << /CFM /AESV3 >> >> /StmF /StdCF")]
        public void Any_other_lock_is_not_opened(string other)
        {
            Assert.Equal(Shut, All(Look(Made(other))));
        }

        [Fact]
        public void That_it_is_locked_is_a_note_where_nobody_forbids_it()
        {
            string Of(int allows)
            {
                // Its key is made of what it allows, so of a file whose pages aren't locked.
                var made = Made("/Filter /Standard /V 4 /R 4 /P " + allows, drawing: "0 g 10 10 20 20 re f");
                made.Change(5, "null");
                var said = Look(made);
                return All(said) + "; " + All(said, "notes");
            }
            Assert.Equal("; " + Guarded, Of(-44));
            Assert.Equal(Coarse + "; ", Of(-44 - 2048));
            Assert.Equal(Unprinted + "; ", Of(-44 - 4));
            Assert.Equal(Unprinted + "; ", Of(0));
        }
    }
}
