namespace Ck3ModTools.Clausewitz;

/// <summary>
/// Reads Paradox script into <see cref="PdxNode"/>s without losing a byte.
///
/// Two passes: a lexer that reduces the file to tokens with source offsets, then a recursive
/// descent that walks them. Everything the lexer skipped — whitespace, blank lines, <c>#</c>
/// comments — is recovered by slicing the original text between the offsets and attaching it to the
/// node that follows, so reprinting an unmodified tree gives back the original file exactly. That
/// invariant is checked, not assumed: <see cref="PdxDocument.RoundTrips"/> reprints and compares,
/// and the event loader reports any file that fails rather than silently editing it.
///
/// The grammar is small enough to state in full. Read a token; if an operator follows, it is a
/// <c>key op value</c> or <c>key op { block }</c>; if a brace follows, it is <c>key { block }</c>;
/// otherwise it is a bare token, which is how the <c>0.5 0.2 0.1</c> inside a colour comes through.
/// A brace with nothing before it is an anonymous block. That is the entire language as far as this
/// file is concerned, which is why widgets, effects and triggers appear nowhere below.
/// </summary>
public static class PdxParser
{
    public static PdxDocument Parse(string text, string label = "script")
    {
        var cursor = new Cursor(text, label);
        var roots = cursor.ParseFile(out string epilogue);
        return new PdxDocument(roots, epilogue, text, label);
    }

    private enum Kind { Word, Quoted, Operator, Open, Close, Eof }

    private readonly record struct Token(Kind Kind, int Start, int End, string Text);

    private sealed class Cursor
    {
        private readonly string _src;
        private readonly string _label;
        private readonly List<Token> _tokens;
        private readonly int[] _lineStarts;
        private int _next;

        /// <summary>How far into the source everything emitted so far reaches.</summary>
        private int _consumed;

        public Cursor(string src, string label)
        {
            _src = src;
            _label = label;
            _tokens = Lex(src);
            _lineStarts = LineStarts(src);
        }

        public List<PdxNode> ParseFile(out string epilogue)
        {
            var roots = ParseNodes(depth: 0);

            if (Peek().Kind != Kind.Eof)
                throw new FormatException($"{_label}: unmatched '}}' at {Where(Peek().Start)}");

            // Whatever follows the last node — a trailing newline, a parting comment. Held by the
            // document rather than by a node, because it belongs to no node.
            epilogue = _src[_consumed..];
            return roots;
        }

        private List<PdxNode> ParseNodes(int depth)
        {
            var nodes = new List<PdxNode>();

            while (true)
            {
                var token = Peek();
                if (token.Kind is Kind.Eof or Kind.Close) return nodes;
                nodes.Add(ParseNode(depth));
            }
        }

        private PdxNode ParseNode(int depth)
        {
            // Vanilla's deepest event nests about twenty levels. Two hundred is well past anything
            // hand-written and still shallow enough that the stack survives a malformed file.
            if (depth > 200) throw new FormatException($"{_label}: nesting past 200 levels");

            var first = Peek();
            var node = new PdxNode
            {
                Leading = Take(first.Start),
                SourceStart = first.Start,
                Line = LineOf(first.Start),
            };

            // `{ ... }` with no key: a list whose elements are themselves lists.
            if (first.Kind == Kind.Open)
            {
                ParseBlockInto(node, depth);
                return node;
            }

            if (first.Kind is not (Kind.Word or Kind.Quoted))
                throw new FormatException($"{_label}: unexpected '{first.Text}' at {Where(first.Start)}");

            Emit(first);
            node.Key = first.Text;

            var after = Peek();

            if (after.Kind == Kind.Operator)
            {
                node.KeyOpGap = Take(after.Start);
                Emit(after);
                node.Operator = after.Text;

                var value = Peek();
                node.OpValueGap = Take(value.Start);

                if (value.Kind == Kind.Open)
                {
                    ParseBlockInto(node, depth);
                }
                else if (value.Kind is Kind.Word or Kind.Quoted)
                {
                    Emit(value);
                    node.Value = value.Text;
                }
                else
                {
                    throw new FormatException(
                        $"{_label}: '{node.Key} {node.Operator}' has no value at {Where(value.Start)}");
                }
            }
            else if (after.Kind == Kind.Open)
            {
                // `key { ... }`. Not what the wiki documents, but the game accepts it and vanilla
                // ships it, so rejecting it would mean refusing files that load fine.
                node.OpValueGap = Take(after.Start);
                ParseBlockInto(node, depth);
            }
            else
            {
                node.IsBare = true;
            }

            return node;
        }

        private void ParseBlockInto(PdxNode node, int depth)
        {
            var open = Peek();
            Emit(open);
            node.HasBlock = true;

            foreach (var child in ParseNodes(depth + 1)) node.Children.Add(child);

            var close = Peek();
            if (close.Kind != Kind.Close)
                throw new FormatException(
                    $"{_label}: block opened at {Where(open.Start)} is never closed");

            node.InnerTrailing = Take(close.Start);
            Emit(close);
        }

        private Token Peek() => _tokens[_next];

        /// <summary>Consumes a token and marks the source up to its end as accounted for.</summary>
        private void Emit(Token token)
        {
            _next++;
            _consumed = token.End;
        }

        /// <summary>The unemitted source up to <paramref name="upto"/> — the trivia between tokens.</summary>
        private string Take(int upto)
        {
            string text = _src[_consumed..upto];
            _consumed = upto;
            return text;
        }

        private string Where(int offset) => $"line {LineOf(offset)}";

        private int LineOf(int offset)
        {
            int index = Array.BinarySearch(_lineStarts, offset);
            return index >= 0 ? index + 1 : ~index;
        }

        private static int[] LineStarts(string src)
        {
            var starts = new List<int> { 0 };
            for (int i = 0; i < src.Length; i++)
                if (src[i] == '\n') starts.Add(i + 1);
            return [.. starts];
        }
    }

    /// <summary>
    /// Splits the file into tokens, dropping whitespace and comments on the floor — the parser
    /// recovers them from the gaps between offsets, so nothing is actually lost.
    /// </summary>
    private static List<Token> Lex(string src)
    {
        var tokens = new List<Token>();
        int i = 0;

        while (i < src.Length)
        {
            char c = src[i];

            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (c == '#')
            {
                while (i < src.Length && src[i] != '\n') i++;
                continue;
            }

            if (c == '{') { tokens.Add(new Token(Kind.Open, i, i + 1, "{")); i++; continue; }
            if (c == '}') { tokens.Add(new Token(Kind.Close, i, i + 1, "}")); i++; continue; }

            if (c == '"')
            {
                int start = i++;
                while (i < src.Length && src[i] != '"')
                {
                    // Only a quote is escapable; a lone backslash in a path such as
                    // gfx\interface\icon.dds is a literal, and treating it as an escape would eat
                    // the character after it.
                    if (src[i] == '\\' && i + 1 < src.Length && src[i + 1] == '"') i++;
                    i++;
                }
                if (i < src.Length) i++;
                tokens.Add(new Token(Kind.Quoted, start, i, src[start..i]));
                continue;
            }

            if (c is '=' or '<' or '>' or '!' or '?')
            {
                int start = i;
                i++;
                if (i < src.Length && src[i] == '=') i++;

                string text = src[start..i];

                // A lone '!' or '?' is not an operator — '?' shows up inside identifiers in
                // conditional localisation and '!' has no unary form here. Fall through and let it
                // be read as a word so the file still parses.
                if (text is "=" or "==" or "!=" or ">=" or "<=" or ">" or "<" or "?=")
                {
                    tokens.Add(new Token(Kind.Operator, start, i, text));
                    continue;
                }

                i = start;
            }

            int wordStart = i;
            while (i < src.Length && !IsWordBreak(src[i])) i++;

            // A character that breaks words but starts nothing valid would loop forever otherwise.
            if (i == wordStart) i++;

            tokens.Add(new Token(Kind.Word, wordStart, i, src[wordStart..i]));
        }

        tokens.Add(new Token(Kind.Eof, src.Length, src.Length, ""));
        return tokens;
    }

    /// <summary>
    /// What ends a bare token. Everything not listed is allowed inside one, which is deliberate:
    /// identifiers here legitimately contain dots (<c>my_ns.0001</c>), colons (<c>scope:actor</c>),
    /// at signs (<c>@value</c>), dollars (<c>$PARAM$</c>) and brackets (<c>[GetPlayer]</c>).
    /// </summary>
    private static bool IsWordBreak(char c) =>
        char.IsWhiteSpace(c) || c is '{' or '}' or '=' or '<' or '>' or '#' or '"';
}
