namespace RoslynMcp.Core.ProjectSystem.Evaluation;

/// <summary>
/// Evaluates MSBuild condition expressions: <c>==</c>, <c>!=</c>, <c>&lt;</c>, <c>&gt;</c>, <c>and</c>,
/// <c>or</c>, <c>!</c>, parentheses, <c>Exists()</c> and <c>HasTrailingSlash()</c>.
/// Anything it cannot understand evaluates to <c>false</c>.
/// </summary>
public sealed class ConditionEvaluator(Func<string, bool> pathExists)
{
    public bool Evaluate(string? condition, IReadOnlyDictionary<string, string> properties)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            return true;
        }

        try
        {
            var parser = new Parser(Tokenize(condition), properties, pathExists);
            var result = parser.ParseOr();
            return parser.AtEnd && result;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '\'')
            {
                var end = text.IndexOf('\'', i + 1);
                if (end < 0)
                {
                    throw new FormatException("Unterminated string in condition.");
                }

                tokens.Add(new Token(TokenKind.String, text[(i + 1)..end]));
                i = end + 1;
            }
            else if (c is '(' or ')' or ',')
            {
                tokens.Add(new Token(TokenKind.Symbol, c.ToString()));
                i++;
            }
            else if (c is '=' or '!' or '<' or '>')
            {
                var twoChar = i + 1 < text.Length && text[i + 1] == '=';
                tokens.Add(new Token(TokenKind.Symbol, twoChar ? text.Substring(i, 2) : c.ToString()));
                i += twoChar ? 2 : 1;
            }
            else if (c == '$' && i + 1 < text.Length && text[i + 1] == '(')
            {
                var end = ClosingParenthesis(text, i + 1);
                tokens.Add(new Token(TokenKind.String, text[i..(end + 1)]));
                i = end + 1;
            }
            else
            {
                var start = i;
                while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] is not ('(' or ')' or '\'' or '=' or '!' or '<' or '>' or ','))
                {
                    i++;
                }

                tokens.Add(new Token(TokenKind.Word, text[start..i]));
            }
        }

        return tokens;
    }

    /// <summary>The ')' closing the '(' at <paramref name="open"/>, skipping quoted text: "$(Name.EndsWith('x'))".</summary>
    private static int ClosingParenthesis(string text, int open)
    {
        var depth = 0;
        for (var i = open; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '(':
                    depth++;
                    break;
                case ')' when --depth == 0:
                    return i;
                case '\'' or '"' or '`':
                    var close = text.IndexOf(text[i], i + 1);
                    i = close < 0 ? text.Length : close;
                    break;
                default:
                    break;
            }
        }

        return text.Length - 1;
    }

    private enum TokenKind
    {
        String,
        Word,
        Symbol,
    }

    private sealed record Token(TokenKind Kind, string Text)
    {
        public bool Is(string text) => Kind != TokenKind.String && string.Equals(Text, text, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Parser(List<Token> tokens, IReadOnlyDictionary<string, string> properties, Func<string, bool> pathExists)
    {
        private int _position;

        public bool AtEnd => _position >= tokens.Count;

        private Token? Current => AtEnd ? null : tokens[_position];

        public bool ParseOr()
        {
            var left = ParseAnd();
            while (Current?.Is("or") == true)
            {
                _position++;
                left = ParseAnd() || left;
            }

            return left;
        }

        private bool ParseAnd()
        {
            var left = ParseNot();
            while (Current?.Is("and") == true)
            {
                _position++;
                left = ParseNot() && left;
            }

            return left;
        }

        private bool ParseNot()
        {
            if (Current?.Is("!") == true)
            {
                _position++;
                return !ParseNot();
            }

            return ParsePrimary();
        }

        private bool ParsePrimary()
        {
            if (Current?.Is("(") == true)
            {
                _position++;
                var inner = ParseOr();
                Expect(")");
                return inner;
            }

            if (Current is { Kind: TokenKind.Word } word && _position + 1 < tokens.Count && tokens[_position + 1].Is("("))
            {
                return ParseFunction(word.Text);
            }

            var left = ParseOperand();
            var op = Current;
            if (op is null || op.Kind != TokenKind.Symbol || op.Text is not ("==" or "!=" or "<" or ">" or "<=" or ">="))
            {
                return string.Equals(left, "true", StringComparison.OrdinalIgnoreCase);
            }

            _position++;
            var right = ParseOperand();
            return Compare(left, op.Text, right);
        }

        private bool ParseFunction(string name)
        {
            _position += 2;
            var argument = ParseOperand();
            Expect(")");
            return name.ToUpperInvariant() switch
            {
                "EXISTS" => argument.Length > 0 && pathExists(argument),
                "HASTRAILINGSLASH" => argument.EndsWith('/') || argument.EndsWith('\\'),
                _ => false,
            };
        }

        private string ParseOperand()
        {
            var token = Current ?? throw new FormatException("Unexpected end of condition.");
            _position++;
            return token.Kind == TokenKind.Symbol
                ? throw new FormatException($"Unexpected '{token.Text}'.")
                : PropertyExpander.Expand(token.Text, properties).Trim();
        }

        private void Expect(string symbol)
        {
            if (Current?.Is(symbol) != true)
            {
                throw new FormatException($"Expected '{symbol}'.");
            }

            _position++;
        }

        private static bool Compare(string left, string op, string right)
        {
            if (op is "==" or "!=")
            {
                var equal = string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
                return op == "==" ? equal : !equal;
            }

            if (!TryParseNumber(left, out var l) || !TryParseNumber(right, out var r))
            {
                return false;
            }

            var comparison = l.CompareTo(r);
            return op switch
            {
                "<" => comparison < 0,
                ">" => comparison > 0,
                "<=" => comparison <= 0,
                _ => comparison >= 0,
            };
        }

        private static bool TryParseNumber(string text, out Version version)
        {
            var trimmed = text.TrimStart('v', 'V');
            if (!trimmed.Contains('.', StringComparison.Ordinal))
            {
                trimmed += ".0";
            }

            return Version.TryParse(trimmed, out version!);
        }
    }
}
