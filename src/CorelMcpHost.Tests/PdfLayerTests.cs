using Xunit;

namespace CorelMcpHost.Tests
{
    /// <summary>What lies on a layer that isn't printed isn't there, and is told.</summary>
    public sealed class PdfLayerTests : PdfTests
    {
        private const string Off = "layers that are switched off, so nothing on them is printed: ";

        /// <summary>A card with something black, what is written, and two layers, A (5) and B (6), of which the file says that.</summary>
        private static PdfMade Layered(string usual, string drawing, string more = "")
        {
            var made = Card("0 0 0 1 k 10 10 5 5 re f 0 1 0 0 k " + drawing, "/Properties << /A 5 0 R /B 6 0 R /Both 7 0 R >> /XObject << /Form 8 0 R >>");
            made.Change(1, "<< /Type /Catalog /Pages 2 0 R /OCProperties << /OCGs [5 0 R 6 0 R] /D << " + usual + " >> >> >>");
            made.Add("<< /Type /OCG /Name (A) /Usage << /Print << /PrintState /ON >> >> >>");
            made.Add("<< /Type /OCG /Name (B) /Usage << /Print << /PrintState /OFF >> >> >>");
            made.Add("<< /Type /OCMD " + (more.Contains("/OCGs") ? "" : "/OCGs [5 0 R 6 0 R] ") + more + " >>");
            made.Stream("/Subtype /Form /BBox [0 0 90 50]", "/OC /A BDC 20 20 5 5 re f");
            return made;
        }

        private const string Field = " 20 20 5 5 re f ", OnA = "/OC /A BDC" + Field + "EMC ", OnB = "/OC /B BDC" + Field + "EMC ";

        [Theory]
        [InlineData("", OnA, "", 2)]
        [InlineData("/OFF [5 0 R]", OnA, "A", 1)]
        [InlineData("/OFF [5 0 R]", OnB, "", 2)]
        [InlineData("/BaseState /OFF", OnA + OnB, "A, B", 1)]
        [InlineData("/BaseState /OFF /ON [5 0 R]", OnA + OnB, "B", 2)]
        [InlineData("/BaseState /ON /ON [5 0 R] /OFF [6 0 R]", OnA + OnB, "B", 2)]
        // what is switched when it is printed
        [InlineData("/OFF [5 0 R] /AS [<< /Event /Print /Category [/Print] /OCGs [5 0 R 6 0 R] >>]", OnA + OnB, "B", 2)]
        [InlineData("/OFF [5 0 R] /AS [<< /Event /View /Category [/Print] /OCGs [5 0 R 6 0 R] >>]", OnA + OnB, "A", 2)]
        [InlineData("/OFF [5 0 R] /AS [<< /Event /Print /Category [/Print] /OCGs [6 0 R] >>]", OnA + OnB, "A, B", 1)]
        // where a layer begins and ends
        [InlineData("/OFF [5 0 R]", "/OC /A BDC EMC" + Field, "", 2)]
        [InlineData("/OFF [5 0 R]", "/OC /B BDC /OC /A BDC EMC" + Field + "EMC", "", 2)]
        [InlineData("/OFF [5 0 R]", "/OC /A BDC /OC /B BDC EMC" + Field + "EMC" + Field, "A", 2)]
        [InlineData("/OFF [5 0 R]", "/OC /A BDC /Span BMC EMC" + Field + "EMC", "A", 1)]
        [InlineData("/OFF [5 0 R]", "/Span /A BDC" + Field + "EMC", "", 2)] // no layer, only a mark
        [InlineData("/OFF [5 0 R]", "EMC" + Field, "", 2)]
        // one that is never left ends with the drawing it began in
        [InlineData("/OFF [5 0 R]", "/Form Do" + Field, "A", 2)]
        [InlineData("/OFF [6 0 R]", "/Form Do" + Field, "", 3)]
        public void What_lies_on_a_layer_is_printed_when_that_is_on(string usual, string drawing, string off, int shapes)
        {
            var said = Look(Layered(usual, drawing));
            Assert.Equal((off.Length > 0 ? Off + off : "", "", "cmyk " + shapes), (All(said, "notes"), All(said), Inks(said)));
        }

        [Theory]
        // A is on, B is off
        [InlineData("", "")]
        [InlineData("/P /AnyOn", "")]
        [InlineData("/P /AllOn", "B")]
        [InlineData("/P /AnyOff", "")]
        [InlineData("/P /AllOff", "B")]
        [InlineData("/OCGs 6 0 R", "B")]
        [InlineData("/OCGs [6 0 R] /P /AllOff", "")]
        [InlineData("/OCGs [6 0 R] /P /AnyOff", "")]
        [InlineData("/OCGs [5 0 R] /P /AnyOff", null)] // hidden by one that is on: there is none to name
        [InlineData("/OCGs [5 0 R] /P /AllOn", "")]
        [InlineData("/OCGs [] /P /AnyOn", "")] // none: it says nothing
        [InlineData("/VE [/Not 5 0 R]", "B")]
        [InlineData("/VE [/Not 6 0 R] /P /AllOn", "")] // it is what counts
        [InlineData("/VE [/And 5 0 R 6 0 R]", "B")]
        [InlineData("/VE [/Or 5 0 R 6 0 R]", "")]
        [InlineData("/VE [/And 5 0 R [/Not 6 0 R]]", "")]
        [InlineData("/VE [/Or 6 0 R [/Not [/Or 5 0 R 6 0 R]]]", "B")]
        [InlineData("/VE [/Not]", "")]
        public void What_lies_under_a_condition_is_printed_when_that_holds(string condition, string off)
        {
            var said = Look(Layered("/OFF [6 0 R]", "/OC /Both BDC" + Field + "EMC", condition));
            Assert.Equal((off == "" ? "cmyk 2" : "cmyk 1", string.IsNullOrEmpty(off) ? "" : Off + off, ""), (Inks(said), All(said, "notes"), All(said)));
        }

        [Theory]
        [InlineData("/Not", "5 0 R 6 0 R", "B")]
        [InlineData("/And", "5 0 R 5 0 R", "")]
        [InlineData("/Or", "6 0 R 6 0 R", "B")]
        public void A_condition_made_of_the_same_ones_over_and_over_takes_no_longer_than_a_plain_one(string how, string of, string off)
        {
            // Each of twelve lists has the next one eight times, and none of them settles it: looked at anew each time, that is
            // 70 billion looks.
            var made = Layered("/OFF [6 0 R]", "/OC /Both BDC" + Field + "EMC", "/VE 9 0 R");
            for (var i = 0; i < 12; i++) made.Add("[" + how + string.Concat(System.Linq.Enumerable.Repeat(" " + (10 + i) + " 0 R", 8)) + "]");
            made.Add("[" + how + " " + of + "]");
            var said = Look(made.Bytes(), null, new CorelMcp.Host.Looking(System.TimeSpan.FromSeconds(20)));
            Assert.Equal((off == "" ? "cmyk 2" : "cmyk 1", off == "" ? "" : Off + off), (Inks(said), All(said, "notes")));
        }

        [Theory]
        [InlineData("5 0 R", "cmyk 3, gray 1", "")]
        [InlineData("6 0 R", "cmyk 1", Off + "B")]
        [InlineData("7 0 R", "cmyk 3, gray 1", "")]
        public void A_picture_a_form_and_a_note_say_themselves_which_layer_they_are_on(string on, string printed, string told)
        {
            var made = Layered("/OFF [6 0 R]", "/Own Do /Dots Do");
            var form = made.Stream("/Subtype /Form /BBox [0 0 90 50] /OC " + on, Field);
            var dots = made.Stream("/Subtype /Image /Width 1 /Height 1 /BitsPerComponent 8 /ColorSpace /DeviceCMYK /OC " + on, "\u0010\u0010\u0010\u0010");
            var note = made.Add("<< /Subtype /Stamp /F 4 /Rect [100 50 120 60] /AP << /N 8 0 R >> /OC " + on + " >>"); // what is on it is gray
            made.Change(4, "<< /Type /Page /Parent 2 0 R /Contents 3 0 R /Annots [" + note + " 0 R] /Resources << /XObject << /Own " + form + " 0 R /Dots " +
                           dots + " 0 R >> /Properties << /A 5 0 R >> >> >>");
            var said = Look(made);
            Assert.Equal((printed, told.Length > 0), (Inks(said), All(said, "notes").Contains(Off + "B")));
        }
    }
}
