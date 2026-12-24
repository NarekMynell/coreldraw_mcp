using System;
using System.Text;

namespace CorelMcp.Json
{
    /// <summary>
    /// JSON for a model to read. CorelDRAW counts in inches, so a coordinate comes with the noise of a conversion
    /// (22.535590277777779): a millionth is precise enough, and a whole number needs no ".0".
    /// </summary>
    internal static class BriefJson
    {
        public static string Of(JsonValue value)
        {
            var text = new StringBuilder();
            Write(text, value);
            return text.ToString();
        }

        private static void Write(StringBuilder text, JsonValue value)
        {
            var many = value as JsonArray;
            var one = value as JsonObject;
            if (one != null)
            {
                text.Append('{');
                var first = true;
                foreach (var key in one.Keys)
                {
                    if (!first) text.Append(',');
                    first = false;
                    JsonText.WriteString(text, key);
                    text.Append(':');
                    Write(text, one[key]);
                }
                text.Append('}');
            }
            else if (many != null)
            {
                text.Append('[');
                for (var i = 0; i < many.Count; i++)
                {
                    if (i > 0) text.Append(',');
                    Write(text, many[i]);
                }
                text.Append(']');
            }
            else if (value != null && value.Type == JsonType.Float) text.Append(Number(value.Value<double>()));
            else (value ?? JsonValue.Null).Write(text, false, 0);
        }

        private static string Number(double value)
        {
            var written = JsonNumber.Format(Math.Abs(value) < 1e9 ? Math.Round(value, 6) : value);
            return written.EndsWith(".0", StringComparison.Ordinal) ? written.Substring(0, written.Length - 2) : written;
        }
    }
}
