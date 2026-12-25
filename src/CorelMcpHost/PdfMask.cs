using System;
using System.Collections.Generic;

namespace CorelMcp.Host
{
    /// <summary>
    /// What says how much of other things is seen where: a drawing of its own, that isn't seen itself. As light as it is somewhere,
    /// or as much as it covers there, so much of them is.
    /// </summary>
    internal sealed class PdfMask
    {
        /// <summary>Its drawing: where that lies on the page, what it may use, and in how many others it is.</summary>
        public PdfStream Drawing;
        public Turn At;
        public PdfDict Resources;
        public int Depth;

        /// <summary>Another number for each, for no two are drawn with the same things.</summary>
        public int Number;

        /// <summary>It goes by how light it is, and lies on that colour; else by how much it covers, and lies on nothing.</summary>
        public bool IsLight;
        public PdfLook Ground;

        /// <summary>What makes something else of that; and whether it isn't told here what.</summary>
        public PdfFunction Turned;
        public bool IsLost;

        /// <summary>What it is drawn with, gone through once something is seen through it.</summary>
        public List<PdfMark> Marks;

        /// <summary>For whoever looks along the page's sides: what it lets through there, each side found once.</summary>
        public readonly PdfLet[] Known = new PdfLet[4];

        /// <summary>How much it lets through where so much of it is light, or covers; no number: nobody can tell.</summary>
        public float Lets(float much)
        {
            return IsLost ? float.NaN : Turned == null || float.IsNaN(much) ? much : (float)Math.Max(0, Math.Min(1, Turned.At(much)[0]));
        }
    }
}
