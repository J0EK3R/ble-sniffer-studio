// Wireshark-like display filter over dissected frames: parser with position-accurate errors and a bounded evaluator.
//
// Grammar:  expr    := or
//           or      := and ( "||" and )*
//           and     := not ( "&&" not )*
//           not     := "!" not | primary
//           primary := "(" expr ")" | field | field op value | field "in" "{" item+ "}"
//           op      := == != < <= > >= contains startswith
//           item    := value | value ".." value
// A bare field is true when the frame has the field. "==" and "!=" are both false when the field is absent;
// when a field occurs several times, "==" is true if any occurrence equals and "!=" if none does.
// Cost: the text is limited to 500 characters and nesting to 24, evaluation walks the tree once per term (a tree has
// at most 1500 nodes), so one frame costs a small, bounded amount of work.

using System.Globalization;
using System.Text;

namespace BleSnifferStudio.Dissection;

/// <summary>
/// A filter expression that is malformed; <see cref="Position"/> is the zero-based character offset.
/// </summary>
public sealed class DisplayFilterException(string message, int position) : Exception($"{message} (at position {position})")
{
    /// <summary>
    /// Zero-based character offset of the problem in the filter text.
    /// </summary>
    public int Position { get; } = position;
}

/// <summary>
/// A compiled display filter.
/// </summary>
public sealed class DisplayFilter
{
    /// <summary>
    /// Longest accepted filter text.
    /// </summary>
    public const int MaxLength = 500;

    private const int MaxDepth = 24;
    private const int MaxSetItems = 64;

    private readonly Expr _root;

    private DisplayFilter(string text, Expr root)
    {
        Text = text;
        _root = root;
    }

    /// <summary>
    /// The source text.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Parses <paramref name="text"/>; throws <see cref="DisplayFilterException"/> with a message that names the problem.
    /// </summary>
    public static DisplayFilter Compile(string text, FieldCatalog catalog)
    {
        if (text.Length > MaxLength)
        {
            throw new DisplayFilterException($"the filter is longer than {MaxLength} characters", MaxLength);
        }

        var parser = new Parser(Lexer.Tokens(text), catalog, text.Length);
        return new DisplayFilter(text, parser.Parse());
    }

    /// <summary>
    /// True when the frame satisfies the filter.
    /// </summary>
    public bool Match(DissectedFrame frame) => _root.Eval(new Subject(frame));

    // ------------------------------------------------------------------ lexer

    private enum T { LParen, RParen, LBrace, RBrace, Not, And, Or, Op, Word, Number, String, Address, Range, End }

    private readonly record struct Token(T Type, string Text, int Pos, long Number = 0);

    private static class Lexer
    {
        public static List<Token> Tokens(string s)
        {
            var list = new List<Token>();
            var i = 0;
            while (true)
            {
                while (i < s.Length && char.IsWhiteSpace(s[i]))
                {
                    i++;
                }

                if (i >= s.Length)
                {
                    list.Add(new Token(T.End, "", s.Length));
                    return list;
                }

                list.Add(Next(s, ref i));
            }
        }

        private static Token Next(string s, ref int i)
        {
            var start = i;
            var c = s[i];
            string two = i + 1 < s.Length ? s.Substring(i, 2) : "";
            switch (c)
            {
                case '(': i++; return new Token(T.LParen, "(", start);
                case ')': i++; return new Token(T.RParen, ")", start);
                case '{': i++; return new Token(T.LBrace, "{", start);
                case '}': i++; return new Token(T.RBrace, "}", start);
                case '"': return String(s, ref i);
            }

            switch (two)
            {
                case "&&": i += 2; return new Token(T.And, two, start);
                case "||": i += 2; return new Token(T.Or, two, start);
                case "==" or "!=" or "<=" or ">=": i += 2; return new Token(T.Op, two, start);
                case "..": i += 2; return new Token(T.Range, two, start);
            }

            if (c == '!')
            {
                i++;
                return new Token(T.Not, "!", start);
            }

            if (c is '<' or '>')
            {
                i++;
                return new Token(T.Op, c.ToString(), start);
            }

            if (IsAddress(s, i))
            {
                i += 17;
                return new Token(T.Address, s.Substring(start, 17).ToUpperInvariant(), start);
            }

            if (char.IsAsciiDigit(c) || (c == '-' && i + 1 < s.Length && char.IsAsciiDigit(s[i + 1])))
            {
                return Number(s, ref i);
            }

            if (char.IsAsciiLetter(c) || c == '_')
            {
                while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_' || (s[i] == '.' && i + 1 < s.Length && s[i + 1] != '.')))
                {
                    i++;
                }

                return new Token(T.Word, s[start..i], start);
            }

            throw new DisplayFilterException($"unexpected character '{c}'", start);
        }

        // Six hex pairs separated by colons (a device address).
        private static bool IsAddress(string s, int at)
        {
            if (at + 17 > s.Length)
            {
                return false;
            }

            for (var k = 0; k < 17; k++)
            {
                var ch = s[at + k];
                if (k % 3 == 2 ? ch != ':' : !char.IsAsciiHexDigit(ch))
                {
                    return false;
                }
            }

            return at + 17 == s.Length || !char.IsAsciiLetterOrDigit(s[at + 17]);
        }

        private static Token Number(string s, ref int i)
        {
            var start = i;
            var negative = s[i] == '-';
            if (negative)
            {
                i++;
            }

            var hex = i + 1 < s.Length && s[i] == '0' && s[i + 1] is 'x' or 'X';
            if (hex)
            {
                i += 2;
            }

            var digits = i;
            while (i < s.Length && (hex ? char.IsAsciiHexDigit(s[i]) : char.IsAsciiDigit(s[i])))
            {
                i++;
            }

            var ok = long.TryParse(s.AsSpan(digits, i - digits), hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var value);
            if (!ok || i == digits || (i < s.Length && (char.IsAsciiLetter(s[i]) || s[i] == '_')))
            {
                throw new DisplayFilterException($"'{s[start..Math.Min(s.Length, i + 1)]}' is not a valid number", start);
            }

            return new Token(T.Number, s[start..i], start, negative ? -value : value);
        }

        private static Token String(string s, ref int i)
        {
            var start = i++;
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != '"')
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    i++;
                }

                sb.Append(s[i++]);
            }

            if (i >= s.Length)
            {
                throw new DisplayFilterException("the string is not closed (missing \")", start);
            }

            i++;
            return new Token(T.String, sb.ToString(), start);
        }
    }

    // ------------------------------------------------------------------ parser

    private sealed class Parser(List<Token> tokens, FieldCatalog catalog, int length)
    {
        private int _at;
        private int _depth;

        public Expr Parse()
        {
            if (tokens[0].Type == T.End)
            {
                throw new DisplayFilterException("the filter is empty", 0);
            }

            var expr = Or();
            if (Peek.Type != T.End)
            {
                throw new DisplayFilterException($"unexpected '{Peek.Text}'; expected && or || or the end of the filter", Peek.Pos);
            }

            return expr;
        }

        private Token Peek => tokens[_at];

        private Expr Or()
        {
            var left = And();
            while (Peek.Type == T.Or)
            {
                _at++;
                left = new Or(left, And());
            }

            return left;
        }

        private Expr And()
        {
            var left = Not();
            while (Peek.Type == T.And)
            {
                _at++;
                left = new And(left, Not());
            }

            return left;
        }

        private Expr Not()
        {
            Enter();
            try
            {
                if (Peek.Type == T.Not)
                {
                    _at++;
                    return new Not(Not());
                }

                return Primary();
            }
            finally
            {
                _depth--;
            }
        }

        private void Enter()
        {
            if (++_depth > MaxDepth)
            {
                throw new DisplayFilterException($"the filter is nested deeper than {MaxDepth} levels", Peek.Pos);
            }
        }

        private Expr Primary()
        {
            var token = Peek;
            if (token.Type == T.LParen)
            {
                _at++;
                var inner = Or();
                if (Peek.Type != T.RParen)
                {
                    throw new DisplayFilterException("missing ')'", Peek.Type == T.End ? length : Peek.Pos);
                }

                _at++;
                return inner;
            }

            if (token.Type != T.Word)
            {
                throw new DisplayFilterException(token.Type == T.End ? "the filter ends where a field name is expected" : $"expected a field name, found '{token.Text}'", token.Pos);
            }

            _at++;
            CheckField(token);
            var next = Peek;
            if (next.Type == T.Op || (next.Type == T.Word && next.Text is "contains" or "startswith"))
            {
                _at++;
                var op = next.Text;
                return new Compare(token.Text, op, Value(op));
            }

            if (next.Type == T.Word && next.Text == "in")
            {
                _at++;
                return InSet(token.Text);
            }

            return new Exists(token.Text);
        }

        private void CheckField(Token word)
        {
            if (catalog.Contains(word.Text))
            {
                return;
            }

            var hints = catalog.Suggest(word.Text);
            var tail = hints.Count > 0 ? "; did you mean " + string.Join(", ", hints.Select(h => $"'{h}'")) + "?" : "; see the field list in docs/dissectors.md";
            throw new DisplayFilterException($"unknown field '{word.Text}'{tail}", word.Pos);
        }

        private Literal Value(string op)
        {
            var token = Peek;
            if (token.Type is T.Number or T.String or T.Address)
            {
                _at++;
                return new Literal(token.Type == T.Number ? null : token.Text, token.Type == T.Number ? token.Number : null, token.Text);
            }

            var found = token.Type == T.End ? "the end of the filter" : $"'{token.Text}'";
            var hint = token.Type == T.Word ? " (text values need quotes, for example \"att\")" : "";
            throw new DisplayFilterException($"expected a number, a quoted string or an address after '{op}', found {found}{hint}", token.Type == T.End ? length : token.Pos);
        }

        private Expr InSet(string field)
        {
            if (Peek.Type != T.LBrace)
            {
                throw new DisplayFilterException("expected '{' after 'in'", Peek.Type == T.End ? length : Peek.Pos);
            }

            _at++;
            var items = new List<(Literal From, Literal? To)>();
            while (Peek.Type != T.RBrace)
            {
                if (Peek.Type == T.End)
                {
                    throw new DisplayFilterException("missing '}'", length);
                }

                if (items.Count >= MaxSetItems)
                {
                    throw new DisplayFilterException($"a set has at most {MaxSetItems} items", Peek.Pos);
                }

                var from = Value("in");
                Literal? to = null;
                if (Peek.Type == T.Range)
                {
                    _at++;
                    to = Value("..");
                    if (from.Number is null || to.Number is null)
                    {
                        throw new DisplayFilterException("a range needs numbers on both sides", tokens[_at - 1].Pos);
                    }
                }

                items.Add((from, to));
            }

            _at++;
            if (items.Count == 0)
            {
                throw new DisplayFilterException("the set is empty", tokens[_at - 1].Pos);
            }

            return new InSet(field, items);
        }
    }

    // ------------------------------------------------------------------ evaluation

    // The frame as seen by one evaluation: field lookup including the pseudo fields.
    private sealed class Subject(DissectedFrame frame)
    {
        public DissectedFrame Frame { get; } = frame;

        // All values of a field; each value is the node (real fields) or null with the pseudo value set.
        public IEnumerable<Value> Values(string field)
        {
            switch (field)
            {
                case "seq":
                    return [new Value(Frame.Seq, null, null)];
                case "len":
                    return [new Value(Frame.Data.Length, null, null)];
                case "summary":
                    return [new Value(null, Frame.Summary, null)];
                case "frame.dongle":
                    return Frame.Dongle is { } dongle ? [new Value(null, dongle, null)] : []; // several dongles only
                case "proto":
                    return Protocols().Select(p => new Value(null, p, null));
                case "dir":
                    return Nodes("ll.dir").Select(From);
                case "malformed" or "inferred" or "encrypted" or "truncated" or "warning" or "error":
                    return Frame.Flags.HasFlag(Enum.Parse<NodeFlags>(field, true)) ? [new Value(1, null, null)] : [];
                default:
                    return Nodes(field).Select(From);
            }
        }

        // The top protocol and the protocol of every top-level node ("ble.att" counts as "att").
        private IEnumerable<string> Protocols()
        {
            yield return Frame.Protocol;
            foreach (var root in Frame.Roots)
            {
                if (root.Abbrev is { } abbrev)
                {
                    yield return abbrev.StartsWith("ble.", StringComparison.Ordinal) ? abbrev[4..] : abbrev;
                }
            }
        }

        private IEnumerable<FieldNode> Nodes(string abbrev)
        {
            var stack = new Stack<FieldNode>(Frame.Roots.Reverse());
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node.Abbrev == abbrev)
                {
                    yield return node;
                }

                foreach (var child in node.Children.Reverse())
                {
                    stack.Push(child);
                }
            }
        }

        private static Value From(FieldNode node) => new(
            node.Value.Type is FieldType.UInt or FieldType.Bool ? (long)node.Value.Number : node.Value.Type == FieldType.Int ? (long)node.Value.Number : null,
            node.Value.Type is FieldType.Text or FieldType.Address or FieldType.Uuid ? node.Value.Text : null,
            node);
    }

    private readonly record struct Value(long? Number, string? Text, FieldNode? Node)
    {
        // Text a string literal is compared with: the value text, else the display text of the node.
        public IEnumerable<string> Strings()
        {
            if (Text is not null)
            {
                yield return Text;
            }

            if (Node?.Display is { } display)
            {
                yield return display;
            }

            if (Node is { Value.Type: FieldType.Bytes } bytes)
            {
                yield return Convert.ToHexString(bytes.Value.Bytes.Span);
            }
        }
    }

    private sealed record Literal(string? Text, long? Number, string Source)
    {
        public bool Equals(Value value)
        {
            if (Number is { } n)
            {
                return value.Number == n;
            }

            return value.Strings().Any(s => SameText(s, Text!)) || (value.Node is { Value.Type: FieldType.Uuid } && SameUuid(value.Text, Text!));
        }

        private static bool SameText(string a, string b) => string.Equals(a.Replace(":", ""), b.Replace(":", ""), StringComparison.OrdinalIgnoreCase);

        private static bool SameUuid(string? a, string b) => a is not null && Uuid.TryParse(a, out var x) && Uuid.TryParse(b, out var y) && x == y;
    }

    private abstract record Expr
    {
        public abstract bool Eval(Subject subject);
    }

    private sealed record Or(Expr Left, Expr Right) : Expr
    {
        public override bool Eval(Subject subject) => Left.Eval(subject) || Right.Eval(subject);
    }

    private sealed record And(Expr Left, Expr Right) : Expr
    {
        public override bool Eval(Subject subject) => Left.Eval(subject) && Right.Eval(subject);
    }

    private sealed record Not(Expr Inner) : Expr
    {
        public override bool Eval(Subject subject) => !Inner.Eval(subject);
    }

    private sealed record Exists(string Field) : Expr
    {
        public override bool Eval(Subject subject) => subject.Values(Field).Any();
    }

    private sealed record InSet(string Field, List<(Literal From, Literal? To)> Items) : Expr
    {
        public override bool Eval(Subject subject) =>
            subject.Values(Field).Any(v => Items.Any(i => i.To is { } to ? v.Number >= i.From.Number && v.Number <= to.Number : i.From.Equals(v)));
    }

    private sealed record Compare(string Field, string Op, Literal Literal) : Expr
    {
        public override bool Eval(Subject subject)
        {
            var values = subject.Values(Field).ToList();
            return Op switch
            {
                "==" => values.Any(Literal.Equals),
                "!=" => values.Count > 0 && !values.Any(Literal.Equals),
                "contains" => values.Any(v => v.Strings().Any(s => s.Contains(Literal.Text ?? Literal.Source, StringComparison.OrdinalIgnoreCase))),
                "startswith" => values.Any(v => v.Strings().Any(s => s.StartsWith(Literal.Text ?? Literal.Source, StringComparison.OrdinalIgnoreCase))),
                _ => values.Any(v => Order(v)),
            };
        }

        // < <= > >= need numbers on both sides; other combinations are false (no error at run time).
        private bool Order(Value value)
        {
            if (value.Number is not { } n || Literal.Number is not { } m)
            {
                return false;
            }

            return Op switch { "<" => n < m, "<=" => n <= m, ">" => n > m, _ => n >= m };
        }
    }
}
