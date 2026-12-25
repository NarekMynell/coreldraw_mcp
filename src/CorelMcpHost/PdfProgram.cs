using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CorelMcp.Host
{
    /// <summary>
    /// A function that is written as a little program (type 4): the numbers it is given lie on a stack, and those that are left
    /// there are what it makes. It has no way to go round and round, so it ends.
    /// </summary>
    internal sealed class PdfProgram : PdfFunction
    {
        /// <summary>It has no more words than that, and no more lies on its stack.</summary>
        private const int Longest = 10000, Highest = 100;

        /// <summary>Numbers, words, and lists of the same: what is done only if something is so.</summary>
        private List<object> _steps;

        /// <returns>null: it is none, or a word in it means nothing.</returns>
        public static PdfProgram Of(PdfFile file, PdfStream stream, double[] domain)
        {
            var range = file.Numbers(stream?.Dict["Range"], 2);
            if (range == null || !(file.Read(stream) is byte[] data)) return null;
            var words = Regex.Matches(Regex.Replace(Encoding.GetEncoding(28591).GetString(data), "%[^\r\n]*", " "), @"[{}]|[^\s\0{}]+");
            if (words.Count > Longest) return null;
            var open = new Stack<List<object>>();
            List<object> whole = null;
            foreach (Match word in words)
            {
                if (whole != null || open.Count == 0 && word.Value != "{") return null;
                if (word.Value == "{") open.Push(new List<object>());
                else if (word.Value == "}")
                {
                    var done = open.Pop();
                    if (open.Count == 0) whole = done;
                    else open.Peek().Add(done);
                }
                else if (double.TryParse(word.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) open.Peek().Add(number);
                else open.Peek().Add(word.Value);
            }
            var made = whole == null ? null : new PdfProgram { Makes = range.Length / 2, _steps = whole };
            return made == null || made.Made(Enumerable.Range(0, domain.Length / 2).Select(i => (domain[2 * i] + domain[2 * i + 1]) / 2).ToArray()).Any(double.IsNaN)
                ? null : made;
        }

        protected override double[] Made(double[] of)
        {
            var stack = of.Cast<object>().ToList();
            try
            {
                Run(_steps, stack);
                return stack.GetRange(stack.Count - Makes, Makes).Cast<double>().ToArray();
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidCastException)
            {
                return Enumerable.Repeat(double.NaN, Makes).ToArray(); // it asks for what isn't there
            }
        }

        private static void Run(List<object> steps, List<object> stack)
        {
            foreach (var step in steps)
            {
                if (step is string word) Do(word, stack);
                else stack.Add(step);
                if (stack.Count > Highest) throw new ArgumentException("the stack is full");
            }
        }

        private static void Do(string word, List<object> stack)
        {
            object Take()
            {
                var top = stack[stack.Count - 1];
                stack.RemoveAt(stack.Count - 1);
                return top;
            }
            double Number() => (double)Take();
            void One(Func<double, double> of) => stack.Add(of(Number()));
            void Two(Func<double, double, object> of)
            {
                var second = Number();
                stack.Add(of(Number(), second));
            }
            // Of what is so or not, or of whole numbers bit by bit.
            void Either(Func<bool, bool, bool> of, Func<int, int, int> bits)
            {
                object second = Take(), first = Take();
                stack.Add(first is bool one ? of(one, (bool)second) : (object)(double)bits((int)(double)first, (int)(double)second));
            }

            switch (word)
            {
                case "abs": One(Math.Abs); break;
                case "add": Two((a, b) => a + b); break;
                case "atan": Two((a, b) => (Math.Atan2(a, b) * 180 / Math.PI + 360) % 360); break;
                case "ceiling": One(Math.Ceiling); break;
                case "cos": One(a => Math.Cos(a * Math.PI / 180)); break;
                case "cvi": case "truncate": One(Math.Truncate); break;
                case "cvr": One(a => a); break;
                case "div": Two((a, b) => a / b); break;
                case "exp": Two((a, b) => Math.Pow(a, b)); break;
                case "floor": One(Math.Floor); break;
                case "idiv": Two((a, b) => Math.Truncate(a / b)); break;
                case "ln": One(Math.Log); break;
                case "log": One(Math.Log10); break;
                case "mod": Two((a, b) => a % b); break;
                case "mul": Two((a, b) => a * b); break;
                case "neg": One(a => -a); break;
                case "round": One(a => Math.Floor(a + 0.5)); break;
                case "sin": One(a => Math.Sin(a * Math.PI / 180)); break;
                case "sqrt": One(Math.Sqrt); break;
                case "sub": Two((a, b) => a - b); break;

                case "and": Either((a, b) => a && b, (a, b) => a & b); break;
                case "or": Either((a, b) => a || b, (a, b) => a | b); break;
                case "xor": Either((a, b) => a != b, (a, b) => a ^ b); break;
                case "not": stack.Add(Take() is var said && said is bool so ? !so : (object)(double)~(int)(double)said); break;
                case "bitshift": Two((a, b) => (double)(Math.Abs(b) > 31 ? 0 : b > 0 ? (int)a << (int)b : (int)a >> (int)-b)); break;
                case "true": stack.Add(true); break;
                case "false": stack.Add(false); break;
                case "eq": stack.Add(Equals(Take(), Take())); break;
                case "ne": stack.Add(!Equals(Take(), Take())); break;
                case "ge": Two((a, b) => a >= b); break;
                case "gt": Two((a, b) => a > b); break;
                case "le": Two((a, b) => a <= b); break;
                case "lt": Two((a, b) => a < b); break;

                case "if":
                    var then = (List<object>)Take();
                    if ((bool)Take()) Run(then, stack);
                    break;
                case "ifelse":
                    List<object> otherwise = (List<object>)Take(), first = (List<object>)Take();
                    Run((bool)Take() ? first : otherwise, stack);
                    break;

                case "copy":
                    var many = (int)Number();
                    stack.AddRange(stack.GetRange(stack.Count - many, many));
                    break;
                case "dup": stack.Add(stack[stack.Count - 1]); break;
                case "exch": stack.Insert(stack.Count - 2, Take()); break;
                case "index": stack.Add(stack[stack.Count - 2 - (int)Number()]); break;
                case "pop": Take(); break;
                case "roll":
                    int by = (int)Number(), count = (int)Number();
                    var some = stack.GetRange(stack.Count - count, count);
                    stack.RemoveRange(stack.Count - count, count);
                    for (var i = 0; i < count; i++) stack.Add(some[((i - by) % count + count) % count]);
                    break;
                default: throw new ArgumentException(word);
            }
        }
    }
}
