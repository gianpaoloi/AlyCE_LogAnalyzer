using System.Text;
using System.Text.RegularExpressions;

namespace LogAnalyzer.Models.Query;

/// <summary>Fields a query term can address. Bare terms address <see cref="Message"/>.</summary>
public enum QueryField
{
    Message,
    Logger,
    Level,
    Environment,
    Company,
    Username,
    Cid,
    ThreadId,
    SourceFile,
}

/// <summary>One node of a parsed search query. See <see cref="LogQueryParser"/> for the grammar.</summary>
public abstract record QueryNode;

/// <summary>All children must match. Juxtaposition in the query text is an AND.</summary>
public sealed record AndNode(IReadOnlyList<QueryNode> Children) : QueryNode;

/// <summary>At least one child must match.</summary>
public sealed record OrNode(IReadOnlyList<QueryNode> Children) : QueryNode;

/// <summary>The inner node must not match.</summary>
public sealed record NotNode(QueryNode Inner) : QueryNode;

/// <summary>
/// A text term against one field. Facet fields (level/environment/company) match exactly
/// unless <see cref="Prefix"/> is set by a trailing <c>*</c>; every other field is a
/// case-insensitive substring, as the search box has always behaved.
/// </summary>
public sealed record TermNode(QueryField Field, string Text, bool Exact, bool Prefix = false) : QueryNode;

/// <summary>
/// A regex term, compiled once at parse time — never per entry. The default engine is
/// <see cref="RegexOptions.NonBacktracking"/>, which cannot be made to hang by a hostile
/// pattern; patterns using constructs it rejects (lookarounds, backreferences) fall back to
/// the classic engine with a per-match timeout, and <see cref="UsedFallbackEngine"/> says so.
/// </summary>
public sealed record RegexNode(QueryField Field, Regex Pattern, bool UsedFallbackEngine = false) : QueryNode;

/// <summary>
/// Outcome of parsing the search box. An empty query is valid with a null
/// <see cref="Root"/> (no constraint); a syntax error carries a message and the character
/// position it points at, so the UI can show exactly where the query went wrong instead of
/// silently searching for something else.
/// </summary>
public sealed record QueryParseResult(QueryNode? Root, string? Error, int ErrorPosition)
{
    public bool IsValid => Error is null;

    public static readonly QueryParseResult Empty = new(null, null, 0);
}

/// <summary>
/// Parser for the Explorer search box.
///
/// <para>
/// Compatibility first: a query with no syntax in it — no uppercase AND/OR/NOT, no
/// <c>field:</c>, no quotes, no <c>/regex/</c>, no parentheses, no leading <c>-</c> — is one
/// phrase term against the message, byte-for-byte the behaviour the box has always had,
/// spaces included. Lowercase "and"/"or" are ordinary words. Only when a syntax element
/// appears does the full grammar apply, and then juxtaposition means AND.
/// </para>
///
/// <code>
/// query   := orExpr
/// orExpr  := andExpr (OR andExpr)*
/// andExpr := unary (AND? unary)*
/// unary   := NOT unary | '-' unary | '(' orExpr ')' | term
/// term    := field ':' value | '"' phrase '"' | '/' regex '/' flags? | word
/// field   := level | env | environment | company | logger | user | username
///          | cid | thread | threadid | msg | message | source | file
/// value   := word | '"' phrase '"' | '/' regex '/' flags?
/// flags   := [imsx]*
/// </code>
///
/// Hand-rolled recursive descent: the grammar is small, errors must be localised, and a
/// parser library would be a new dependency for ~200 lines.
/// </summary>
public static class LogQueryParser
{
    /// <summary>Longest query accepted; past this it is a paste accident, not a search.</summary>
    public const int MaxQueryLength = 2_000;

    /// <summary>Deepest parenthesis nesting accepted.</summary>
    public const int MaxDepth = 32;

    /// <summary>Most terms accepted in one query.</summary>
    public const int MaxTerms = 100;

    /// <summary>Per-match timeout for regexes on the classic (backtracking) engine.</summary>
    public static readonly TimeSpan RegexMatchTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly Dictionary<string, QueryField> Fields = new(StringComparer.OrdinalIgnoreCase)
    {
        ["level"] = QueryField.Level,
        ["env"] = QueryField.Environment,
        ["environment"] = QueryField.Environment,
        ["company"] = QueryField.Company,
        ["logger"] = QueryField.Logger,
        ["user"] = QueryField.Username,
        ["username"] = QueryField.Username,
        ["cid"] = QueryField.Cid,
        ["thread"] = QueryField.ThreadId,
        ["threadid"] = QueryField.ThreadId,
        ["msg"] = QueryField.Message,
        ["message"] = QueryField.Message,
        ["source"] = QueryField.SourceFile,
        ["file"] = QueryField.SourceFile,
    };

    /// <summary>Field names for error messages and the syntax help.</summary>
    public static IReadOnlyCollection<string> FieldNames => Fields.Keys;

    /// <summary>True for the fields backed by a facet index, which match exactly by default.</summary>
    public static bool IsFacet(QueryField field) =>
        field is QueryField.Level or QueryField.Environment or QueryField.Company;

    /// <summary>Parses <paramref name="text"/>; never throws for bad input.</summary>
    public static QueryParseResult Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return QueryParseResult.Empty;

        var trimmed = text.Trim();
        if (trimmed.Length > MaxQueryLength)
            return new QueryParseResult(null, $"Query is too long (max {MaxQueryLength} characters).", MaxQueryLength);

        if (!HasSyntax(trimmed))
        {
            // The historical behaviour: the whole text is one phrase in the message.
            return new QueryParseResult(
                new TermNode(QueryField.Message, trimmed, Exact: false), null, 0);
        }

        var parser = new Parser(trimmed);
        try
        {
            var root = parser.ParseQuery();
            return new QueryParseResult(root, null, 0);
        }
        catch (QuerySyntaxException ex)
        {
            return new QueryParseResult(null, ex.Message, ex.Position);
        }
    }

    /// <summary>
    /// Whether the text uses any query syntax. This is the compatibility gate: no syntax,
    /// no grammar — the text stays one phrase, exactly as before this feature existed.
    /// </summary>
    private static bool HasSyntax(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var atTermStart = i == 0 || char.IsWhiteSpace(text[i - 1]) || text[i - 1] == '(';
            if (!atTermStart) continue;

            var c = text[i];
            if (c is '(' or ')' or '"') return true;
            if (c == '-' && i + 1 < text.Length && !char.IsWhiteSpace(text[i + 1])) return true;
            if (c == '/' && FindRegexEnd(text, i) > i) return true;

            // A word: operator, or field:value with a known field, or an unknown field
            // (which must surface as an error, not as a literal search).
            var end = i;
            while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] is not ('(' or ')')) end++;
            var word = text[i..end];
            if (word is "AND" or "OR" or "NOT") return true;

            var colon = word.IndexOf(':');
            if (colon > 1 && colon < word.Length - 1 && word[..colon].All(char.IsLetter))
                return true;

            i = end - 1;
        }

        return false;
    }

    /// <summary>
    /// Index of the closing <c>/</c> of a regex starting at <paramref name="start"/>, or -1.
    /// Escapes and character classes are honoured, so <c>/[/]/</c> and <c>/a\/b/</c> work.
    /// </summary>
    internal static int FindRegexEnd(string text, int start)
    {
        var inClass = false;
        for (var i = start + 1; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\') { i++; continue; }
            if (c == '[') inClass = true;
            else if (c == ']') inClass = false;
            else if (c == '/' && !inClass) return i;
            else if (c == '\n') return -1;
        }

        return -1;
    }

    private sealed class QuerySyntaxException(string message, int position) : Exception(message)
    {
        public int Position { get; } = position;
    }

    private sealed class Parser(string text)
    {
        private int _pos;
        private int _terms;

        public QueryNode ParseQuery()
        {
            var node = ParseOr(depth: 0);
            SkipSpaces();
            if (_pos < text.Length)
                throw Error($"Unexpected '{text[_pos]}'.", _pos);
            return node;
        }

        private QueryNode ParseOr(int depth)
        {
            var first = ParseAnd(depth);
            if (!ConsumeKeyword("OR")) return first;

            var children = new List<QueryNode> { first };
            do { children.Add(ParseAnd(depth)); } while (ConsumeKeyword("OR"));
            return new OrNode(children);
        }

        private QueryNode ParseAnd(int depth)
        {
            var first = ParseUnary(depth);
            var children = new List<QueryNode> { first };

            while (true)
            {
                var save = _pos;
                SkipSpaces();
                if (_pos >= text.Length || text[_pos] == ')' || PeekKeyword("OR"))
                {
                    _pos = save;
                    break;
                }

                ConsumeKeyword("AND");   // optional: juxtaposition is AND too
                children.Add(ParseUnary(depth));
            }

            return children.Count == 1 ? first : new AndNode(children);
        }

        private QueryNode ParseUnary(int depth)
        {
            if (depth > MaxDepth)
                throw Error($"Parentheses nested too deeply (max {MaxDepth}).", _pos);

            SkipSpaces();
            if (_pos >= text.Length)
                throw Error("Query ends where a term was expected.", _pos);

            if (ConsumeKeyword("NOT"))
                return new NotNode(ParseUnary(depth + 1));

            if (text[_pos] == '-' && _pos + 1 < text.Length && !char.IsWhiteSpace(text[_pos + 1]))
            {
                _pos++;
                return new NotNode(ParseUnary(depth + 1));
            }

            if (text[_pos] == '(')
            {
                var open = _pos++;
                var inner = ParseOr(depth + 1);
                SkipSpaces();
                if (_pos >= text.Length || text[_pos] != ')')
                    throw Error("Missing closing ')'.", open);
                _pos++;
                return inner;
            }

            return ParseTerm();
        }

        private QueryNode ParseTerm()
        {
            SkipSpaces();
            if (_pos >= text.Length)
                throw Error("Query ends where a term was expected.", _pos);
            if (++_terms > MaxTerms)
                throw Error($"Too many terms (max {MaxTerms}).", _pos);

            var start = _pos;
            var c = text[_pos];

            if (c == '"')
                return new TermNode(QueryField.Message, ReadQuoted(), Exact: false);

            if (c == '/')
            {
                if (FindRegexEnd(text, _pos) <= _pos)
                    throw Error("Missing closing '/' for regex.", start);
                return ReadRegex(QueryField.Message);
            }

            var word = ReadWord();
            if (word.Length == 0)
                throw Error($"Unexpected '{c}'.", start);

            var colon = word.IndexOf(':');
            if (colon > 1 && word[..colon].All(char.IsLetter))
            {
                var fieldName = word[..colon];
                if (!Fields.TryGetValue(fieldName, out var field))
                {
                    throw Error(
                        $"Unknown field '{fieldName}'. Known fields: {string.Join(", ", Fields.Keys.Order())}.",
                        start);
                }

                var inline = word[(colon + 1)..];
                if (inline.Length > 0)
                    return MakeTerm(field, inline);

                // field:"quoted phrase" or field:/regex/ — the value follows the colon.
                if (_pos < text.Length && text[_pos] == '"')
                    return MakeTerm(field, ReadQuoted());
                if (_pos < text.Length && text[_pos] == '/')
                {
                    if (FindRegexEnd(text, _pos) <= _pos)
                        throw Error("Missing closing '/' for regex.", _pos);
                    return ReadRegex(field);
                }

                throw Error($"Field '{fieldName}' needs a value after ':'.", start + colon);
            }

            return new TermNode(QueryField.Message, word, Exact: false);
        }

        private static TermNode MakeTerm(QueryField field, string value)
        {
            if (IsFacet(field) && value.EndsWith('*') && value.Length > 1)
                return new TermNode(field, value[..^1], Exact: false, Prefix: true);
            return new TermNode(field, value, Exact: IsFacet(field));
        }

        /// <summary>Reads a bare word: up to whitespace or a parenthesis. Quotes and slashes inside stay literal.</summary>
        private string ReadWord()
        {
            var start = _pos;
            while (_pos < text.Length && !char.IsWhiteSpace(text[_pos]) && text[_pos] is not ('(' or ')'))
            {
                // field:"quoted" and field:/regex/: the word ends at the colon and the
                // value is read by the caller.
                if (text[_pos] == ':' && _pos + 1 < text.Length && text[_pos + 1] is '"' or '/')
                {
                    _pos++;
                    break;
                }
                _pos++;
            }
            return text[start.._pos];
        }

        /// <summary>Reads a "..." phrase; \" and \\ are escapes, any other backslash stays literal.</summary>
        private string ReadQuoted()
        {
            var open = _pos++;
            var sb = new StringBuilder();
            while (_pos < text.Length)
            {
                var c = text[_pos++];
                if (c == '"') return sb.ToString();
                if (c == '\\' && _pos < text.Length && text[_pos] is '"' or '\\')
                    sb.Append(text[_pos++]);
                else
                    sb.Append(c);
            }

            throw Error("Missing closing '\"'.", open);
        }

        /// <summary>Reads /pattern/flags and compiles it, NonBacktracking first.</summary>
        private RegexNode ReadRegex(QueryField field)
        {
            var start = _pos;
            var end = FindRegexEnd(text, _pos);
            var pattern = text[(_pos + 1)..end];
            _pos = end + 1;

            var options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
            while (_pos < text.Length && text[_pos] is 'i' or 'm' or 's' or 'x')
            {
                options |= text[_pos++] switch
                {
                    'm' => RegexOptions.Multiline,
                    's' => RegexOptions.Singleline,
                    'x' => RegexOptions.IgnorePatternWhitespace,
                    _ => RegexOptions.None,   // 'i': already the default, accepted for familiarity
                };
            }

            if (pattern.Length == 0)
                throw Error("Empty regex.", start);

            try
            {
                return new RegexNode(field,
                    new Regex(pattern, options | RegexOptions.NonBacktracking, RegexMatchTimeout));
            }
            catch (Exception ex) when (ex is ArgumentException or RegexParseException or NotSupportedException)
            {
                // NonBacktracking rejects lookarounds/backreferences. Those are legitimate
                // patterns, so retry on the classic engine — with the timeout that keeps a
                // catastrophic pattern from hanging the scan.
                try
                {
                    return new RegexNode(field,
                        new Regex(pattern, options | RegexOptions.Compiled, RegexMatchTimeout),
                        UsedFallbackEngine: true);
                }
                catch (Exception fallbackEx) when (fallbackEx is ArgumentException or RegexParseException)
                {
                    throw Error($"Invalid regex: {fallbackEx.Message}", start);
                }
            }
        }

        private bool PeekKeyword(string keyword)
        {
            var save = _pos;
            SkipSpaces();
            var found = MatchesKeyword(keyword);
            _pos = save;
            return found;
        }

        private bool ConsumeKeyword(string keyword)
        {
            var save = _pos;
            SkipSpaces();
            if (!MatchesKeyword(keyword))
            {
                _pos = save;
                return false;
            }

            _pos += keyword.Length;
            return true;
        }

        /// <summary>Uppercase keyword at the cursor, not glued to a longer word ("ORANGE" is a term).</summary>
        private bool MatchesKeyword(string keyword)
        {
            if (_pos + keyword.Length > text.Length) return false;
            if (string.CompareOrdinal(text, _pos, keyword, 0, keyword.Length) != 0) return false;
            var after = _pos + keyword.Length;
            return after >= text.Length || char.IsWhiteSpace(text[after]) || text[after] is '(' or ')';
        }

        private void SkipSpaces()
        {
            while (_pos < text.Length && char.IsWhiteSpace(text[_pos])) _pos++;
        }

        private static QuerySyntaxException Error(string message, int position) => new(message, position);
    }
}

/// <summary>
/// Counters gathered while a query runs, shared across the parallel scan chunks. Today it
/// tracks classic-engine regex timeouts: each one is a non-match, but too many means the
/// pattern is pathological and the results would be quietly wrong, so the scan stops and
/// says so instead (<see cref="ThrowIfTooSlow"/>).
/// </summary>
public sealed class QueryEvaluationStats
{
    /// <summary>Timeouts tolerated before the query is refused as too slow.</summary>
    public const long MaxRegexTimeouts = 100;

    private readonly long _maxRegexTimeouts;
    private long _regexTimeouts;
    private volatile bool _tooSlow;

    /// <param name="maxRegexTimeouts">
    /// This run's budget. The Explorer scan uses <see cref="MaxRegexTimeouts"/>; the live buffer
    /// passes a smaller one, because its producer and renderer must not stall on every batch.
    /// </param>
    public QueryEvaluationStats(long maxRegexTimeouts = MaxRegexTimeouts) =>
        _maxRegexTimeouts = Math.Max(0, maxRegexTimeouts);

    public long RegexTimeouts => Interlocked.Read(ref _regexTimeouts);

    /// <summary>
    /// True once the budget is spent. A volatile flag, so a scan can check it on every entry —
    /// checking only every few thousand entries let a pathological pattern burn that many
    /// per-match timeouts before the budget was enforced.
    /// </summary>
    public bool IsTooSlow => _tooSlow;

    internal void NoteRegexTimeout()
    {
        if (Interlocked.Increment(ref _regexTimeouts) > _maxRegexTimeouts)
            _tooSlow = true;
    }

    /// <exception cref="QueryTooSlowException">More timeouts than this run's budget.</exception>
    public void ThrowIfTooSlow()
    {
        if (_tooSlow) throw new QueryTooSlowException(RegexTimeouts);
    }
}

/// <summary>The query's regex timed out so often that its results cannot be trusted.</summary>
public sealed class QueryTooSlowException(long regexTimeouts)
    : Exception($"The search pattern timed out {regexTimeouts:N0} times; simplify the regex.")
{
    public long RegexTimeouts { get; } = regexTimeouts;
}

/// <summary>
/// One finished Explorer query: the matching entries in chronological order, the snapshot
/// version they were read from (a newer publish supersedes them), whether that snapshot was
/// partial, and how many regex timeouts were counted along the way.
/// </summary>
public sealed record QueryResult(
    List<LogEntry> Entries, long DatasetVersion, bool IsPartial, long RegexTimeouts);

/// <summary>Evaluates a parsed query against one entry.</summary>
public static class QueryEvaluator
{
    public static bool Matches(QueryNode node, LogEntry entry, QueryEvaluationStats? stats = null) => node switch
    {
        AndNode and => and.Children.All(child => Matches(child, entry, stats)),
        OrNode or => or.Children.Any(child => Matches(child, entry, stats)),
        NotNode not => !Matches(not.Inner, entry, stats),
        TermNode term => MatchesTerm(term, entry),
        RegexNode regex => MatchesRegex(regex, entry, stats),
        _ => false,
    };

    private static bool MatchesTerm(TermNode term, LogEntry entry)
    {
        var value = FieldValue(term.Field, entry);
        if (value is null) return false;
        if (term.Exact) return string.Equals(value, term.Text, StringComparison.OrdinalIgnoreCase);
        if (term.Prefix) return value.StartsWith(term.Text, StringComparison.OrdinalIgnoreCase);
        return value.IndexOf(term.Text, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool MatchesRegex(RegexNode regex, LogEntry entry, QueryEvaluationStats? stats)
    {
        var value = FieldValue(regex.Field, entry);
        if (value is null) return false;
        try
        {
            return regex.Pattern.IsMatch(value);
        }
        catch (RegexMatchTimeoutException)
        {
            // Classic-engine pattern gone catastrophic on this message: not a match, but
            // counted — past the limit the scan stops rather than under-report in silence.
            stats?.NoteRegexTimeout();
            return false;
        }
    }

    /// <summary>The entry's value for a query field; null when the entry has none.</summary>
    public static string? FieldValue(QueryField field, LogEntry entry) => field switch
    {
        QueryField.Message => entry.Message,
        QueryField.Logger => entry.Logger,
        QueryField.Level => entry.Level,
        QueryField.Environment => entry.Environment,
        QueryField.Company => entry.Company,
        QueryField.Username => entry.Username,
        QueryField.Cid => entry.Cid,
        QueryField.ThreadId => entry.ThreadId,
        QueryField.SourceFile => entry.SourceFile,
        _ => null,
    };

    /// <summary>
    /// Facet constraints that <em>must</em> hold for the query to match: exact
    /// level/environment/company terms on the positive AND spine (the root term itself, or
    /// direct children of nested ANDs). Terms under OR/NOT, prefix terms and regexes are
    /// never extracted — push-down must only ever narrow to a superset of the matches.
    /// Each value is returned separately: <c>level:ERROR AND level:WARN</c> narrows by
    /// either posting list and the evaluator still decides.
    /// </summary>
    public static (IReadOnlyList<string> Levels, IReadOnlyList<string> Environments, IReadOnlyList<string> Companies)
        ExtractFacetConstraints(QueryNode? root)
    {
        var levels = new List<string>();
        var environments = new List<string>();
        var companies = new List<string>();

        void Walk(QueryNode node)
        {
            switch (node)
            {
                case AndNode and:
                    foreach (var child in and.Children) Walk(child);
                    break;
                case TermNode { Exact: true } term:
                    switch (term.Field)
                    {
                        case QueryField.Level: levels.Add(term.Text); break;
                        case QueryField.Environment: environments.Add(term.Text); break;
                        case QueryField.Company: companies.Add(term.Text); break;
                    }
                    break;
            }
        }

        if (root is not null) Walk(root);
        return (levels, environments, companies);
    }
}
