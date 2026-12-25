using System;

namespace CorelMcp.Host
{
    /// <summary>The ways a file knows, by these names, to lay a thing over what lies under it.</summary>
    internal enum PdfBlend
    {
        Normal,
        Multiply,
        Screen,
        Overlay,
        Darken,
        Lighten,
        ColorDodge,
        ColorBurn,
        HardLight,
        SoftLight,
        Difference,
        Exclusion,
        Hue,
        Saturation,
        Color,
        Luminosity
    }

    /// <summary>What comes of two colours in each of these ways, as the standard has it (ISO 32000-2, 11.3.5).</summary>
    internal static class PdfBlends
    {
        /// <summary>The way that is called so; null: none is.</summary>
        public static PdfBlend? Of(string name)
        {
            if (name == "Compatible") return PdfBlend.Normal; // as it was called at first
            return Enum.TryParse(name, out PdfBlend way) && way.ToString() == name ? way : (PdfBlend?)null;
        }

        /// <summary>Whether white laid so changes nothing, whatever it lies on.</summary>
        public static bool NeedsDark(PdfBlend way)
        {
            return way == PdfBlend.Multiply || way == PdfBlend.Darken || way == PdfBlend.ColorBurn;
        }

        /// <summary>Whether nothing that is laid so on white changes it.</summary>
        public static bool KeepsWhite(PdfBlend way)
        {
            switch (way)
            {
                case PdfBlend.Screen:
                case PdfBlend.Overlay:
                case PdfBlend.Lighten:
                case PdfBlend.ColorDodge:
                case PdfBlend.ColorBurn:
                case PdfBlend.SoftLight:
                case PdfBlend.Hue:
                case PdfBlend.Saturation:
                case PdfBlend.Color:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Whether what comes of it is told ink by ink, and there is none where there was none: so an ink with a name of its own can be
        /// laid. What a printer makes of the others with such an ink nobody can tell.
        /// </summary>
        public static bool IsForInks(PdfBlend way)
        {
            return way < PdfBlend.Difference;
        }

        /// <summary>A colour laid on another: red, green and blue, from 0, black, to 1.</summary>
        public static (float r, float g, float b) Mixed(PdfBlend way, (float r, float g, float b) own, (float r, float g, float b) under)
        {
            switch (way)
            {
                case PdfBlend.Hue:
                    return Lit(Strong(own, Strength(under)), Light(under));
                case PdfBlend.Saturation:
                    return Lit(Strong(under, Strength(own)), Light(under));
                case PdfBlend.Color:
                    return Lit(own, Light(under));
                case PdfBlend.Luminosity:
                    return Lit(under, Light(own));
                default:
                    return (Mixed(way, own.r, under.r), Mixed(way, own.g, under.g), Mixed(way, own.b, under.b));
            }
        }

        private static float Mixed(PdfBlend way, float own, float under)
        {
            switch (way)
            {
                case PdfBlend.Multiply:
                    return own * under;
                case PdfBlend.Screen:
                    return own + under - own * under;
                case PdfBlend.Overlay:
                    return Mixed(PdfBlend.HardLight, under, own);
                case PdfBlend.Darken:
                    return Math.Min(own, under);
                case PdfBlend.Lighten:
                    return Math.Max(own, under);
                case PdfBlend.ColorDodge:
                    return under <= 0 ? 0 : under >= 1 - own ? 1 : under / (1 - own);
                case PdfBlend.ColorBurn:
                    return under >= 1 ? 1 : 1 - under >= own ? 0 : 1 - (1 - under) / own;
                case PdfBlend.HardLight:
                    return own <= 0.5f ? 2 * own * under : Mixed(PdfBlend.Screen, 2 * own - 1, under);
                case PdfBlend.SoftLight:
                    if (own <= 0.5f) return under - (1 - 2 * own) * under * (1 - under);
                    return under + (2 * own - 1) * ((under <= 0.25f ? ((16 * under - 12) * under + 4) * under : (float)Math.Sqrt(under)) - under);
                case PdfBlend.Difference:
                    return Math.Abs(own - under);
                case PdfBlend.Exclusion:
                    return own + under - 2 * own * under;
                default:
                    return own;
            }
        }

        /// <summary>How light a colour is.</summary>
        public static float Light((float r, float g, float b) colour)
        {
            return 0.3f * colour.r + 0.59f * colour.g + 0.11f * colour.b;
        }

        /// <summary>The same colour as light as that.</summary>
        private static (float r, float g, float b) Lit((float r, float g, float b) colour, float light)
        {
            var more = light - Light(colour);
            var (least, most) = (Least(colour) + more, Most(colour) + more);
            float One(float part)
            {
                part += more;
                if (least < 0) part = light + (part - light) * light / (light - least);
                if (most > 1) part = light + (part - light) * (1 - light) / (most - light);
                return part;
            }
            return (One(colour.r), One(colour.g), One(colour.b));
        }

        /// <summary>How far a colour is from gray, and the same colour that far.</summary>
        private static float Strength((float r, float g, float b) colour)
        {
            return Most(colour) - Least(colour);
        }

        private static (float r, float g, float b) Strong((float r, float g, float b) colour, float strength)
        {
            var (least, own) = (Least(colour), Strength(colour));
            float One(float part) => own > 0 ? (part - least) * strength / own : 0;
            return (One(colour.r), One(colour.g), One(colour.b));
        }

        private static float Least((float r, float g, float b) colour)
        {
            return Math.Min(colour.r, Math.Min(colour.g, colour.b));
        }

        private static float Most((float r, float g, float b) colour)
        {
            return Math.Max(colour.r, Math.Max(colour.g, colour.b));
        }
    }
}
