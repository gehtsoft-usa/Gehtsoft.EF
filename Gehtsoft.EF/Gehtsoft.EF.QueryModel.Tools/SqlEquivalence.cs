using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Gehtsoft.EF.QueryModel.Tools
{
    /// <summary>
    /// Decides whether two SQL texts are the same statement written differently (CLAUDE/QUERY_MODEL/PHASE_6/PHASE_6_PLAN.md
    /// step 1): the text is parsed into trees by the precedence of SQL, so a pair of parentheses that does not change
    /// the tree does not count and one that does counts. The names of the sources (<c>{__ef_kindN}</c>, and the names
    /// the generator writes itself, <c>entityN</c>, <c>cteN</c>, <c>hierN</c>) and of the parameters the library
    /// generates (<c>{__ef_kindN}</c>, <c>{__ef_kindN}_M</c>, <c>qmpN</c>, <c>leqN</c>, <c>autoN_M</c>, <c>treerootN</c>, and the consumers'
    /// <c>p_param_p_N</c>, <c>const_param_N</c>, <c>autoparamsqN</c>) are mapped one to one
    /// in order of first appearance; a parameter name a caller chose is compared as it is, so a swap of two of them
    /// counts. The text cannot show a swap of two generated parameters: a caller compares the parameters too (as
    /// <c>corpus-diff</c> does).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Precedence, from the lowest: <c>OR</c>, <c>AND</c>, <c>NOT</c>, a comparison (<c>= &lt;&gt; &lt; &gt; &lt;= &gt;=</c>,
    /// <c>[NOT] LIKE</c>, <c>IS [NOT] NULL</c>, <c>[NOT] IN</c>, <c>[NOT] BETWEEN</c>), <c>||</c>, <c>+ -</c>,
    /// <c>* / %</c>, a unary sign, <c>::</c>. <c>AND</c>, <c>OR</c> and <c>||</c> are associative, so their nested
    /// chains are one list; the arithmetic operators are not (left to right). <c>x NOT IN</c>, <c>x NOT LIKE</c>,
    /// <c>NOT EXISTS</c> and <c>IS NOT NULL</c> are the <c>NOT</c> of the positive form.
    /// </para>
    /// <para>
    /// The dialects do not agree where <c>||</c> and the JSON operators (<c>#&gt;&gt; #&gt; -&gt;&gt; -&gt;</c>) stand
    /// against the arithmetic (SQLite binds <c>||</c> tighter than <c>*</c>, Oracle as tight as <c>+</c>, PostgreSQL
    /// looser), so a pair of parentheses that puts one of them under the other is kept as a <c>PAREN</c> node.
    /// </para>
    /// <para>
    /// The canonical form writes every operator as a function of its operands and keeps the clause keywords as they
    /// are. When the parser meets a token it cannot place (a stray parenthesis, an unknown character) the texts are
    /// compared token by token instead, so two texts are never taken as equivalent for a reason the parser does not
    /// understand.
    /// </para>
    /// </remarks>
    public static partial class SqlEquivalence
    {
        /// <summary>Whether the two texts are the same statement.</summary>
        public static bool Equivalent(string a, string b)
        {
            var parserA = new Parser(Tokenize(RenamePlaceholders(a ?? "")));
            var parserB = new Parser(Tokenize(RenamePlaceholders(b ?? "")));
            List<Node> treeA = parserA.Items(false), treeB = parserB.Items(false);
            if (parserA.Unplaced > 0 || parserB.Unplaced > 0)
                return Tokens(a) == Tokens(b);
            return Key(treeA) == Key(treeB);
        }

        // the form compared: every leaf with its length, every node with the number of its children, so no text inside
        // a quoted name or a literal can make two trees look alike
        private static string Key(List<Node> items)
        {
            var key = new StringBuilder();
            foreach (Node item in items)
                item.AppendKey(key);
            return key.ToString();
        }

        /// <summary>The canonical form of a text.</summary>
        public static string Canonical(string sql) => Canonical(sql, out _);

        /// <summary>The canonical form of a text, and the number of tokens the parser could not place.</summary>
        public static string Canonical(string sql, out int unplaced) => Canonical(sql, out unplaced, out _);

        /// <summary>The canonical form of a text, the number of tokens the parser could not place and the first of them.</summary>
        public static string Canonical(string sql, out int unplaced, out string firstUnplaced)
        {
            var parser = new Parser(Tokenize(RenamePlaceholders(sql ?? "")));
            string text = parser.Statement();
            unplaced = parser.Unplaced;
            firstUnplaced = parser.FirstUnplaced;
            return text;
        }

        /// <summary>The tokens of a text with the names mapped, one space apart.</summary>
        public static string Tokens(string sql) => string.Join(" ", Tokenize(RenamePlaceholders(sql ?? "")).Select(t => t.Text));

        // ---- names --------------------------------------------------------------------------------------------

        // a placeholder, or the name the generator writes itself for a source (Phase 9 decision 2): the name the
        // placeholder of the same kind resolves to
        [GeneratedRegex(@"\{__ef_(?<kind>[a-z]+)\d+\}|(?<![A-Za-z0-9_@:$#])(?<kind>entity|cte|hier)\d+(?![A-Za-z0-9])", RegexOptions.CultureInvariant, 1000)]
        private static partial Regex Placeholder();

        private static string RenamePlaceholders(string sql)
        {
            var names = new Dictionary<string, string>(StringComparer.Ordinal);
            var next = new Dictionary<string, int>(StringComparer.Ordinal);
            return Placeholder().Replace(sql, m =>
            {
                if (names.TryGetValue(m.Value, out string name))
                    return name;
                string kind = m.Groups["kind"].Value;
                next.TryGetValue(kind, out int n);
                next[kind] = n + 1;
                name = "{" + kind + n.ToString(CultureInfo.InvariantCulture) + "}";
                names[m.Value] = name;
                return name;
            });
        }

        // ---- tokens -------------------------------------------------------------------------------------------

        private enum Kind
        {
            Name,
            Param,
            Number,
            String,
            Op,
            Open,
            Close,
            Comma,
            Semicolon,
            Other,
        }

        private readonly struct Token
        {
            public Token(Kind kind, string text)
            {
                Kind = kind;
                Text = text;
            }

            public Kind Kind { get; }
            public string Text { get; }
        }

        private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$' || c == '#';

        private static List<Token> Tokenize(string sql)
        {
            var tokens = new List<Token>();
            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int i = 0;
            while (i < sql.Length)
            {
                char c = sql[i];
                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }
                if (c == '\'')
                {
                    int start = i++;
                    while (i < sql.Length)
                    {
                        if (sql[i] == '\'')
                        {
                            if (i + 1 < sql.Length && sql[i + 1] == '\'')
                            {
                                i += 2;
                                continue;
                            }
                            break;
                        }
                        i++;
                    }
                    i = Math.Min(i + 1, sql.Length);
                    tokens.Add(new Token(Kind.String, sql.Substring(start, i - start)));
                    continue;
                }
                if ((c == '@' || c == ':') && i + 1 < sql.Length && (IsNameChar(sql[i + 1]) || sql[i + 1] == '{') && !(c == ':' && i > 0 && sql[i - 1] == ':'))
                {
                    int start = ++i;
                    i = NamePart(sql, i);
                    string name = sql.Substring(start, i - start).ToUpperInvariant();
                    if (IsGeneratedParameter(name))
                    {
                        if (!parameters.TryGetValue(name, out string renamed))
                            parameters[name] = renamed = "?" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                        name = renamed;
                    }
                    else
                        name = "@" + name;
                    tokens.Add(new Token(Kind.Param, name));
                    continue;
                }
                string three = i + 2 < sql.Length ? sql.Substring(i, 3) : null;
                if (three == "#>>" || three == "->>")
                {
                    tokens.Add(new Token(Kind.Op, three));
                    i += 3;
                    continue;
                }
                if (char.IsDigit(c))
                {
                    int start = i;
                    while (i < sql.Length && (char.IsDigit(sql[i]) || sql[i] == '.'))
                        i++;
                    if (i < sql.Length && (sql[i] == 'e' || sql[i] == 'E') && i + 1 < sql.Length && (char.IsDigit(sql[i + 1]) || sql[i + 1] == '-' || sql[i + 1] == '+'))
                    {
                        i += 2;
                        while (i < sql.Length && char.IsDigit(sql[i]))
                            i++;
                    }
                    tokens.Add(new Token(Kind.Number, sql.Substring(start, i - start)));
                    continue;
                }
                if (c == '#' && i + 1 < sql.Length && sql[i + 1] == '>')
                {
                    tokens.Add(new Token(Kind.Op, "#>"));
                    i += 2;
                    continue;
                }
                if (IsNameChar(c) || c == '{' || c == '"' || c == '`' || c == '[')
                {
                    int start = i;
                    i = Name(sql, i);
                    tokens.Add(new Token(Kind.Name, CaseOfName(sql.Substring(start, i - start))));
                    continue;
                }
                switch (c)
                {
                    case '(':
                        tokens.Add(new Token(Kind.Open, "("));
                        i++;
                        continue;
                    case ')':
                        tokens.Add(new Token(Kind.Close, ")"));
                        i++;
                        continue;
                    case ',':
                        tokens.Add(new Token(Kind.Comma, ","));
                        i++;
                        continue;
                    case ';':
                        tokens.Add(new Token(Kind.Semicolon, ";"));
                        i++;
                        continue;
                }
                string two = i + 1 < sql.Length ? sql.Substring(i, 2) : null;
                if (two == "<>" || two == "!=" || two == "<=" || two == ">=" || two == "||" || two == "::" || two == "->")
                {
                    tokens.Add(new Token(Kind.Op, two == "!=" ? "<>" : two));
                    i += 2;
                    continue;
                }
                if ("=<>+-*/%".Contains(c))
                {
                    tokens.Add(new Token(Kind.Op, c.ToString()));
                    i++;
                    continue;
                }
                tokens.Add(new Token(Kind.Other, c.ToString()));
                i++;
            }
            return tokens;
        }

        // the names a placeholder resolves to and the generator writes itself (Phase 9 decision 2: qmpN, leqN, autoN_M,
        // treerootN) and the consumers' own counters (Phase 7 step 0): the SQL parser's constants (p_param_p_N),
        // OData's constants (const_param_N) and the subquery of the generic accessor (autoparamsqN)
        [GeneratedRegex(@"^(\{[a-z]+\d+\}(_\d+)?|QMP\d+|LEQ\d+|AUTO\d+_\d+|TREEROOT\d+|P_PARAM_P_\d+|CONST_PARAM_\d+|AUTOPARAMSQ\d+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 1000)]
        private static partial Regex GeneratedParameter();

        // a name the library generates: made of a name placeholder (renamed by now) or the generator's own pattern
        private static bool IsGeneratedParameter(string name) => GeneratedParameter().IsMatch(name);

        // a name is compared case-insensitively, apart from its quoted parts
        private static string CaseOfName(string name)
        {
            var text = new StringBuilder(name.Length);
            char close = '\0';
            foreach (char c in name)
            {
                if (close != '\0')
                {
                    text.Append(c);
                    if (c == close)
                        close = '\0';
                    continue;
                }
                if (c == '"' || c == '`')
                    close = c;
                else if (c == '[')
                    close = ']';
                text.Append(close != '\0' ? c : char.ToUpperInvariant(c));
            }
            return text.ToString();
        }

        // one part of a name: identifier characters, a placeholder, or a quoted name
        private static int NamePart(string sql, int i)
        {
            if (i >= sql.Length)
                return i;
            char c = sql[i];
            if (c == '"' || c == '`' || c == '[')
            {
                char close = c == '[' ? ']' : c;
                int end = sql.IndexOf(close, i + 1);
                return end < 0 ? sql.Length : end + 1;
            }
            while (i < sql.Length)
            {
                if (sql[i] == '{')
                {
                    int end = sql.IndexOf('}', i);
                    i = end < 0 ? sql.Length : end + 1;
                }
                else if (IsNameChar(sql[i]))
                    i++;
                else
                    break;
            }
            return i;
        }

        // a qualified name: parts separated by dots; the last part may be *
        private static int Name(string sql, int i)
        {
            i = NamePart(sql, i);
            while (i + 1 < sql.Length && sql[i] == '.' && (IsNameChar(sql[i + 1]) || sql[i + 1] == '{' || sql[i + 1] == '"' || sql[i + 1] == '`' || sql[i + 1] == '[' || sql[i + 1] == '*'))
                i = sql[i + 1] == '*' ? i + 2 : NamePart(sql, i + 1);
            return i;
        }

        // ---- trees --------------------------------------------------------------------------------------------

        private static readonly HashSet<string> gArithmetic = new HashSet<string>(StringComparer.Ordinal) { "+", "-", "*", "/", "%", "NEG", "POS" };
        private static readonly HashSet<string> gOtherOperators = new HashSet<string>(StringComparer.Ordinal) { "||", "#>>", "#>", "->>", "->" };

        private sealed class Node
        {
            private Node(string op, string leaf, List<Node> children, bool grouped)
            {
                Op = op;
                Leaf = leaf;
                Children = children;
                Grouped = grouped;
            }

            public string Op { get; }
            public string Leaf { get; }
            public List<Node> Children { get; }

            // written in parentheses of its own
            public bool Grouped { get; }

            public static Node Of(string leaf) => new Node(null, leaf, null, false);

            public static Node Apply(string op, params Node[] children) =>
                new Node(op, null, children.Select(c => KeepParentheses(op, c)).ToList(), false);

            public Node InParentheses() => new Node(Op, Leaf, Children, true);

            // an associative operator: the operands that are the same operator are spliced in
            public static Node Chain(string op, List<Node> operands)
            {
                var list = new List<Node>();
                foreach (Node operand in operands)
                {
                    if (operand.Op == op)
                        list.AddRange(operand.Children);
                    else
                        list.Add(KeepParentheses(op, operand));
                }
                return new Node(op, null, list, false);
            }

            // the parentheses that put an operator whose precedence the dialects do not agree on under another one
            private static Node KeepParentheses(string op, Node child)
            {
                if (!child.Grouped || child.Op == null || child.Op == op)
                    return child;
                bool mixed = (gArithmetic.Contains(op) && gOtherOperators.Contains(child.Op)) ||
                             (gOtherOperators.Contains(op) && (gArithmetic.Contains(child.Op) || gOtherOperators.Contains(child.Op)));
                return mixed ? new Node("PAREN", null, new List<Node> { child }, false) : child;
            }

            public void AppendKey(StringBuilder key)
            {
                if (Op == null)
                {
                    key.Append(Leaf.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(Leaf);
                    return;
                }
                key.Append(Op.Length.ToString(CultureInfo.InvariantCulture)).Append('#').Append(Op)
                   .Append('[').Append(Children.Count.ToString(CultureInfo.InvariantCulture)).Append(']');
                foreach (Node child in Children)
                    child.AppendKey(key);
            }

            public override string ToString() =>
                Op == null ? Leaf : Op + "(" + string.Join(", ", Children.Select(c => c.ToString())) + ")";
        }

        private sealed class Parser
        {
            private const string Between = "BETWEEN";
            private const string Exists = "EXISTS";

            private static readonly HashSet<string> gKeywords = new HashSet<string>(StringComparer.Ordinal)
            {
                "SELECT", "FROM", "WHERE", "GROUP", "ORDER", "BY", "HAVING", "AS", "ON", "JOIN", "LEFT", "RIGHT", "INNER",
                "OUTER", "FULL", "CROSS", "UNION", "ALL", "DISTINCT", "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE",
                "LIMIT", "OFFSET", "FETCH", "NEXT", "FIRST", "ROWS", "ROW", "ONLY", "ASC", "DESC", "WITH", "RECURSIVE",
                "RETURNING", "OUTPUT", "TOP", "AND", "OR", "NOT", "IN", "IS", "LIKE", Between, "ESCAPE", Exists, "CASE",
                "WHEN", "THEN", "ELSE", "END", "NULLS", "USING", "CONNECT", "START", "PRIOR", "BEGIN", "DECLARE", "IF",
                "EXEC", "EXECUTE", "RETURN", "INTERSECT", "EXCEPT", "MINUS", "OVER", "PARTITION",
            };

            // words that are followed by a parenthesis and are not functions
            private static readonly HashSet<string> gNotFunctions = new HashSet<string>(StringComparer.Ordinal)
            {
                "SELECT", "FROM", "WHERE", "AS", "ON", "JOIN", "UNION", "ALL", "INTO", "VALUES", "SET", "AND", "OR", "NOT",
                "IN", "IS", "LIKE", Between, Exists, "WHEN", "THEN", "ELSE", "BY", "HAVING", "WITH", "USING", "OVER",
                "RETURNING", "OUTPUT", "INTERSECT", "EXCEPT", "MINUS",
            };

            private readonly List<Token> mTokens;
            private int mAt;

            public Parser(List<Token> tokens) => mTokens = tokens;

            public int Unplaced { get; private set; }

            public string FirstUnplaced { get; private set; }

            private void NotPlaced(string token)
            {
                if (Unplaced++ == 0)
                    FirstUnplaced = token;
            }

            private bool End => mAt >= mTokens.Count;

            private Token Peek(int ahead = 0) => mAt + ahead < mTokens.Count ? mTokens[mAt + ahead] : new Token(Kind.Other, "");

            private bool IsWord(string word, int ahead = 0) => Peek(ahead).Kind == Kind.Name && Peek(ahead).Text == word;

            private Token Take() => mTokens[mAt++];

            public string Statement()
            {
                var items = Items(false);
                return string.Join(" ", items.Select(n => n.ToString()));
            }

            // a sequence of clause keywords, expressions and punctuation; inside parentheses, up to the closing one
            public List<Node> Items(bool inParentheses)
            {
                var items = new List<Node>();
                while (!End)
                {
                    Token t = Peek();
                    if (t.Kind == Kind.Close)
                    {
                        if (inParentheses)
                            break;
                        NotPlaced(t.Text);
                        items.Add(Node.Of(Take().Text));
                        continue;
                    }
                    if (t.Kind == Kind.Comma || t.Kind == Kind.Semicolon)
                    {
                        items.Add(Node.Of(Take().Text));
                        continue;
                    }
                    if (StartsExpression())
                    {
                        items.Add(Expression());
                        continue;
                    }
                    if (t.Kind == Kind.Other || t.Kind == Kind.Op)
                        NotPlaced(t.Text);
                    items.Add(Node.Of(Take().Text));
                }
                return items;
            }

            private bool StartsExpression()
            {
                Token t = Peek();
                switch (t.Kind)
                {
                    case Kind.Param:
                    case Kind.Number:
                    case Kind.String:
                    case Kind.Open:
                        return true;
                    case Kind.Op:
                        return t.Text == "-" || t.Text == "+" || t.Text == "*";
                    case Kind.Name:
                        if (t.Text == "NOT" || t.Text == Exists || t.Text == "CASE")
                            return true;
                        if (Peek(1).Kind == Kind.Open)
                            return !gNotFunctions.Contains(t.Text);
                        return !gKeywords.Contains(t.Text);
                    default:
                        return false;
                }
            }

            private Node Expression() => Or();

            private Node Or()
            {
                var operands = new List<Node> { And() };
                while (IsWord("OR"))
                {
                    Take();
                    operands.Add(And());
                }
                return operands.Count == 1 ? operands[0] : Node.Chain("OR", operands);
            }

            private Node And()
            {
                var operands = new List<Node> { Not() };
                while (IsWord("AND"))
                {
                    Take();
                    operands.Add(Not());
                }
                return operands.Count == 1 ? operands[0] : Node.Chain("AND", operands);
            }

            private Node Not()
            {
                if (IsWord("NOT"))
                {
                    Take();
                    return Node.Apply("NOT", Not());
                }
                return Comparison();
            }

            private Node Comparison()
            {
                Node left = Concat();
                Token t = Peek();
                if (t.Kind == Kind.Op && (t.Text == "=" || t.Text == "<>" || t.Text == "<" || t.Text == ">" || t.Text == "<=" || t.Text == ">="))
                {
                    Take();
                    return Node.Apply(t.Text, left, Concat());
                }
                if (IsWord("IS"))
                {
                    Take();
                    bool negated = IsWord("NOT");
                    if (negated)
                        Take();
                    if (IsWord("NULL"))
                    {
                        Take();
                        Node isNull = Node.Apply("ISNULL", left);
                        return negated ? Node.Apply("NOT", isNull) : isNull;
                    }
                    NotPlaced("IS " + Peek().Text);
                    return Node.Apply(negated ? "ISNOT" : "IS", left, Concat());
                }
                bool not = IsWord("NOT") && (IsWord("LIKE", 1) || IsWord("IN", 1) || IsWord(Between, 1));
                if (not)
                    Take();
                Node result = null;
                if (IsWord("LIKE"))
                {
                    Take();
                    Node pattern = Concat();
                    result = IsWord("ESCAPE") ? Node.Apply("LIKE", left, pattern, EscapeOf()) : Node.Apply("LIKE", left, pattern);
                }
                else if (IsWord("IN"))
                {
                    Take();
                    result = Node.Apply("IN", left, Primary());
                }
                else if (IsWord(Between))
                {
                    Take();
                    Node low = Concat();
                    if (IsWord("AND"))
                        Take();
                    else
                        NotPlaced("BETWEEN without AND");
                    result = Node.Apply(Between, left, low, Concat());
                }
                if (result == null)
                    return left;
                return not ? Node.Apply("NOT", result) : result;
            }

            private Node EscapeOf()
            {
                Take();
                return Concat();
            }

            // || and the JSON operators: || is associative, the others go left to right
            private Node Concat()
            {
                Node left = Additive();
                while (Peek().Kind == Kind.Op && gOtherOperators.Contains(Peek().Text))
                {
                    string op = Take().Text;
                    Node right = Additive();
                    left = op == "||" ? Node.Chain(op, new List<Node> { left, right }) : Node.Apply(op, left, right);
                }
                return left;
            }

            private Node Additive()
            {
                Node left = Multiplicative();
                while (Peek().Kind == Kind.Op && (Peek().Text == "+" || Peek().Text == "-"))
                {
                    string op = Take().Text;
                    left = Node.Apply(op, left, Multiplicative());
                }
                return left;
            }

            private Node Multiplicative()
            {
                Node left = Unary();
                while (Peek().Kind == Kind.Op && (Peek().Text == "*" || Peek().Text == "/" || Peek().Text == "%"))
                {
                    string op = Take().Text;
                    left = Node.Apply(op, left, Unary());
                }
                return left;
            }

            private Node Unary()
            {
                if (Peek().Kind == Kind.Op && (Peek().Text == "-" || Peek().Text == "+") && Peek(1).Kind != Kind.Close && Peek(1).Kind != Kind.Comma)
                {
                    string op = Take().Text == "-" ? "NEG" : "POS";
                    return Node.Apply(op, Unary());
                }
                Node value = Primary();
                while (Peek().Kind == Kind.Op && Peek().Text == "::")
                {
                    Take();
                    value = Node.Apply("::", value, Primary());
                }
                return value;
            }

            private Node Primary()
            {
                Token t = Peek();
                switch (t.Kind)
                {
                    case Kind.Open:
                    {
                        Take();
                        if (IsWord("SELECT") || IsWord("WITH"))
                        {
                            Node sub = Node.Apply("SUBQUERY", Items(true).ToArray());
                            Close();
                            return sub;
                        }
                        if (Peek().Kind == Kind.Close)
                        {
                            Take();
                            return Node.Apply("LIST");
                        }
                        Node first = Expression();
                        if (Peek().Kind == Kind.Comma)
                        {
                            var list = new List<Node> { first };
                            while (Peek().Kind == Kind.Comma)
                            {
                                Take();
                                list.Add(Expression());
                            }
                            Close();
                            return Node.Apply("LIST", list.ToArray());
                        }
                        Close();
                        return first.InParentheses();      // the parentheses of a single expression only group
                    }
                    case Kind.Name when t.Text == Exists:
                    {
                        Take();
                        return Node.Apply(Exists, Primary());
                    }
                    case Kind.Name when t.Text == "CASE":
                        return Case();
                    case Kind.Name when Peek(1).Kind == Kind.Open && !gNotFunctions.Contains(t.Text):
                    {
                        Take();
                        Take();
                        Node call = Node.Apply("CALL " + t.Text, Items(true).ToArray());
                        Close();
                        return call;
                    }
                    case Kind.Name:
                    case Kind.Param:
                    case Kind.Number:
                    case Kind.String:
                        return Node.Of(Take().Text);
                    case Kind.Op when t.Text == "*":
                        return Node.Of(Take().Text);
                    default:
                        NotPlaced(End ? "(end)" : t.Text);
                        return End ? Node.Of("") : Node.Of(Take().Text);
                }
            }

            private Node Case()
            {
                Take();
                var parts = new List<Node>();
                if (!IsWord("WHEN"))
                    parts.Add(Node.Apply("OPERAND", Expression()));
                while (IsWord("WHEN"))
                {
                    Take();
                    Node when = Expression();
                    if (IsWord("THEN"))
                        Take();
                    else
                        NotPlaced("WHEN without THEN");
                    parts.Add(Node.Apply("WHEN", when, Expression()));
                }
                if (IsWord("ELSE"))
                {
                    Take();
                    parts.Add(Node.Apply("ELSE", Expression()));
                }
                if (IsWord("END"))
                    Take();
                else
                    NotPlaced("CASE without END");
                return Node.Apply("CASE", parts.ToArray());
            }

            private void Close()
            {
                if (Peek().Kind == Kind.Close)
                    Take();
                else
                    NotPlaced(End ? "(end) for )" : Peek().Text + " for )");
            }
        }
    }
}
