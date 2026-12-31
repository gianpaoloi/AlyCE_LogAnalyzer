using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Buffers;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace LogAnalyzer.Services;

/// <summary>A custom pattern and what replaces it. The replacement uses .NET syntax, so <c>$1</c> refers to a group.</summary>
public sealed record AnonymizerRegexRule(string Pattern, string Replacement);

/// <summary>
/// What the anonymizer masks. The JSON shape (see <see cref="Parse"/>) is the one the configuration page edits;
/// the three "replace all" switches are separate checkboxes there, so they are not part of that JSON.
/// </summary>
public sealed class AnonymizerConfig
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Regex patterns are full of characters the default encoder would turn into \uXXXX.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Real values to hide, grouped by a category name; each value becomes "category-N".</summary>
    public Dictionary<string, List<string>> Literals { get; set; } = new();

    /// <summary>User names to hide; each becomes "user-N".</summary>
    public List<string> Users { get; set; } = new();

    /// <summary>Real address → the address shown instead.</summary>
    public Dictionary<string, string> Ips { get; set; } = new();

    /// <summary>Custom rules, applied before everything else.</summary>
    public List<AnonymizerRegexRule> Regex { get; set; } = new();

    /// <summary>Pattern matched against each e-mail address: a match keeps the address as it is. Every other address is replaced.</summary>
    public string? KeepEmails { get; set; }

    /// <summary>
    /// Per literal category: on = every occurrence of its values, as a substring and ignoring case; off = exact
    /// whole-word matches only. A category not listed here is on.
    /// </summary>
    [JsonIgnore] public Dictionary<string, bool> ReplaceAllLiterals { get; set; } = new(StringComparer.Ordinal);

    public bool ReplaceAllFor(string category) => !ReplaceAllLiterals.TryGetValue(category, out var on) || on;

    /// <summary>On: every user name in the logs is replaced. Off: only the listed users.</summary>
    [JsonIgnore] public bool ReplaceAllUsers { get; set; } = true;

    /// <summary>On: every IPv4 address in the logs is replaced (the listed ones by their mapping). Off: only the listed addresses.</summary>
    [JsonIgnore] public bool ReplaceAllIps { get; set; } = true;

    /// <summary>The "reset to default" state: the known literal categories, with no values.</summary>
    public static AnonymizerConfig Empty()
    {
        return new AnonymizerConfig
        {
            Literals = new()
            {
                ["real-app-hosts"] = new(),
                ["real-sql-hosts"] = new(),
                ["RealDatabaseNames"] = new(),
                ["realcustomers"] = new(),
            },
        };
    }

    /// <summary>A sample in the documented shape, for the "load example" button.</summary>
    public static AnonymizerConfig Example()
    {
        return Parse("""
            {
              "literals": {
                "real-app-hosts": ["app-srv.example.test"],
                "real-sql-hosts": ["sql-host-1"],
                "RealDatabaseNames": ["DemoDatabase"],
                "realcustomers": ["acmegroup"]
              },
              "users": ["j.doe", "a.smith"],
              "ips": { "192.0.2.50": "203.0.113.10" },
              "regex": [
                { "pattern": "(?i)\\bDOE JOHN\\b", "replacement": "ROSSI MARIO" }
              ],
              "keepEmails": "(?i)^maintainer@"
            }
            """);
    }

    /// <exception cref="JsonException">The text is not valid JSON for this shape.</exception>
    public static AnonymizerConfig Parse(string json)
    {
        var config = string.IsNullOrWhiteSpace(json)
            ? new AnonymizerConfig()
            : JsonSerializer.Deserialize<AnonymizerConfig>(json, Options) ?? new AnonymizerConfig();

        // An explicit null in the JSON must not leave a collection null.
        config.Literals = (config.Literals ?? new())
            .ToDictionary(p => p.Key, p => (p.Value ?? new()).Where(v => !string.IsNullOrEmpty(v)).ToList());
        config.Users = (config.Users ?? new()).Where(v => !string.IsNullOrEmpty(v)).ToList();
        config.Ips = (config.Ips ?? new()).Where(p => !string.IsNullOrEmpty(p.Key)).ToDictionary(p => p.Key, p => p.Value ?? "");
        config.Regex = (config.Regex ?? new()).Where(r => r is not null && !string.IsNullOrEmpty(r.Pattern))
            .Select(r => r with { Replacement = r.Replacement ?? "" }).ToList();
        if (string.IsNullOrWhiteSpace(config.KeepEmails)) config.KeepEmails = null;
        return config;
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    public AnonymizerConfig Clone()
    {
        var copy = Parse(ToJson());
        copy.ReplaceAllLiterals = new Dictionary<string, bool>(ReplaceAllLiterals, StringComparer.Ordinal);
        copy.ReplaceAllUsers = ReplaceAllUsers;
        copy.ReplaceAllIps = ReplaceAllIps;
        return copy;
    }
}

/// <summary>
/// Rewrites log text so it can be shared: custom regex rules, e-mail addresses, literal values, user names and
/// IPv4 addresses are replaced by stable stand-ins (the same input always gives the same output within one
/// instance, so the logs stay correlatable). Thread-safe, so the parallel loader shares one instance.
/// </summary>
public sealed class LogAnonymizer
{
    // Per match, per step. A pathological custom pattern on a crafted line must cost
    // milliseconds, not seconds, and must never silently skip the steps after it.
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(250);

    private long _incompleteTexts;

    /// <summary>
    /// How many texts could not be fully anonymized because a step timed out. Anything above
    /// zero means the output may still contain values a rule was meant to hide: callers that
    /// produce a shareable result must say so instead of presenting it as fully anonymized.
    /// </summary>
    public long IncompleteCount => Volatile.Read(ref _incompleteTexts);

    // One Regex instance per thread, never one shared by every worker: a Regex caches a
    // single runner, so contended workers allocate a fresh runner for almost every match
    // (measured: about 112 MB allocated per 200k messages at degree 4, versus ~0 with a
    // thread-local instance, which was also faster). The placeholder maps below stay
    // shared, so the same value still gets the same stand-in on every thread.
    private static readonly ThreadLocal<Regex> EmailRx = new(() => new Regex(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, MatchTimeout));

    private static readonly ThreadLocal<Regex> IpRx = new(() => new Regex(
        @"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?!\.?\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, MatchTimeout));

    // Past this many listed values the alternation is left interpreted: compiling a huge one costs more than it saves.
    private const int CompileUpToValues = 500;
    private const int MaxCachedFields = 50_000;
    private const int MaxCachedFieldLength = 256;

    /// <summary>
    /// A pattern plus a cheap vectorized pre-check. Most lines contain none of the listed values, so the regex
    /// (and the allocations of its replace) only runs when the pre-check finds a candidate.
    /// </summary>
    private sealed record Needle(ThreadLocal<Regex> Rx, SearchValues<string> Quick, SpanEvaluator Evaluator)
    {
        public string Apply(string text) =>
            text.AsSpan().ContainsAny(Quick) ? ReplaceMatches(Rx.Value!, text, Evaluator) : text;
    }

    private readonly List<(ThreadLocal<Regex> Rx, string Replacement)> _rules = new();
    private readonly ThreadLocal<Regex>? _keepEmails;
    private readonly List<Needle> _literals = new();
    private readonly bool _allUsers;
    private readonly bool _allIps;
    private readonly Needle? _usersRx;
    private readonly SpanEvaluator _emailEvaluator;
    private readonly SpanEvaluator _ipEvaluator;
    private readonly ConcurrentDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> _emailLookup;
    private readonly ConcurrentDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> _ipLookup;
    private readonly ConcurrentDictionary<string, string> _fieldCache = new(StringComparer.Ordinal);
    private int _fieldCacheSize;
    private readonly Dictionary<string, string> _userMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _ipMap = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, string> _dynamicUsers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _dynamicIps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _emails = new(StringComparer.OrdinalIgnoreCase);
    private int _userCounter;
    private bool _allCompanies;
    private string _customerLabel = "company";
    private readonly Dictionary<string, string> _customerMap = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _dynamicCompanies = new(StringComparer.OrdinalIgnoreCase);
    private int _companyCounter;
    private readonly ConcurrentDictionary<string, string> _dynamicEnvironments = new(StringComparer.OrdinalIgnoreCase);
    private int _environmentCounter;
    private int _ipCounter;
    private int _emailCounter;

    /// <exception cref="ArgumentException">A regex in the configuration is not valid.</exception>
    public static LogAnonymizer Create(AnonymizerConfig config) => new(config);

    private LogAnonymizer(AnonymizerConfig config)
    {
        _emailEvaluator = EvaluateEmail;
        _ipEvaluator = EvaluateIp;
        _emailLookup = _emails.GetAlternateLookup<ReadOnlySpan<char>>();
        _ipLookup = _dynamicIps.GetAlternateLookup<ReadOnlySpan<char>>();

        foreach (var rule in config.Regex)
        {
            // Compile once here so an invalid pattern is reported at configuration time;
            // each thread then compiles its own instance on first use (see EmailRx).
            try { _ = CompileUserPattern(rule.Pattern); }
            catch (ArgumentException ex) { throw new ArgumentException($"Invalid regex \"{rule.Pattern}\": {ex.Message}", ex); }
            var pattern = rule.Pattern;
            _rules.Add((new ThreadLocal<Regex>(() => CompileUserPattern(pattern)), rule.Replacement));
        }

        if (config.KeepEmails is { } keep)
        {
            try { _ = CompileUserPattern(keep); }
            catch (ArgumentException ex) { throw new ArgumentException($"Invalid keepEmails regex: {ex.Message}", ex); }
            _keepEmails = new ThreadLocal<Regex>(() => CompileUserPattern(keep));
        }

        foreach (var (category, values) in config.Literals)
        {
            var distinct = values.Distinct(StringComparer.Ordinal).ToList();
            var label = LabelFor(category);

            // The customers category with "replace all" also covers the Company field: every company becomes a stand-in,
            // even when the list is empty, since the real names are exactly what is not known up front.
            if (label == "company" && config.ReplaceAllFor(category))
            {
                _allCompanies = true;
                _customerLabel = label;
                for (var i = 0; i < distinct.Count; i++) _customerMap.TryAdd(distinct[i], $"{label}-{i + 1}");
                _companyCounter = distinct.Count;
            }

            if (distinct.Count == 0) continue;

            var replaceAll = config.ReplaceAllFor(category);
            var map = new Dictionary<string, string>(replaceAll ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            for (var i = 0; i < distinct.Count; i++) map.TryAdd(distinct[i], $"{label}-{i + 1}");

            _literals.Add(BuildNeedle(distinct, map, ignoreCase: replaceAll, wholeWord: !replaceAll));
        }

        _allUsers = config.ReplaceAllUsers;
        var users = config.Users.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = 0; i < users.Count; i++) _userMap[users[i]] = $"user-{i + 1}";
        _userCounter = users.Count;
        if (users.Count > 0) _usersRx = BuildNeedle(users, _userMap, ignoreCase: true, wholeWord: true);

        _allIps = config.ReplaceAllIps;
        foreach (var (real, fake) in config.Ips) _ipMap[real.Trim()] = fake;
    }

    /// <summary>"RealDatabaseNames" → "databasenames": the category name without its "real" prefix, used as the stand-in's stem.</summary>
    private static string LabelFor(string category)
    {
        var label = System.Text.RegularExpressions.Regex.Replace(category.Trim(), @"^real[-_\s]*", "", RegexOptions.IgnoreCase);
        label = (label.Length == 0 ? category.Trim() : label).ToLowerInvariant();

        // "customers" are the companies of the Company field, so their stand-ins are named after it.
        return label == "customers" ? "company" : label;
    }

    /// <summary>
    /// Compiles a user pattern on the non-backtracking engine when it can (linear time, no
    /// catastrophic backtracking on a crafted line), falling back to the classic engine with
    /// the short timeout for patterns that need lookaround or backreferences.
    /// </summary>
    private static Regex CompileUserPattern(string pattern)
    {
        try
        {
            return new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, MatchTimeout);
        }
        catch (ArgumentException)
        {
            // Either invalid, or valid but not expressible without backtracking. The classic
            // compile rethrows for the invalid case, so the caller reports it the same way.
            return new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled, MatchTimeout);
        }
        catch (NotSupportedException)
        {
            return new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Compiled, MatchTimeout);
        }
    }

    private static Needle BuildNeedle(List<string> values, Dictionary<string, string> map, bool ignoreCase, bool wholeWord)
    {
        // Longest first, so a value that contains another one wins over it.
        var body = string.Join("|", values.OrderByDescending(v => v.Length).Select(Regex.Escape));
        var pattern = wholeWord ? $@"(?<!\w)(?:{body})(?!\w)" : $"(?:{body})";
        var options = RegexOptions.CultureInvariant
            | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None)
            | (values.Count <= CompileUpToValues ? RegexOptions.Compiled : RegexOptions.None);
        _ = new Regex(pattern, options, MatchTimeout);   // validate now, compile per thread on first use
        var quick = SearchValues.Create(values.ToArray(), ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        var lookup = map.GetAlternateLookup<ReadOnlySpan<char>>();
        return new Needle(new ThreadLocal<Regex>(() => new Regex(pattern, options, MatchTimeout)),
                          quick, span => lookup.TryGetValue(span, out var stand) ? stand : span.ToString());
    }

    /// <summary>
    /// Anonymizes a short, highly repeated field (logger, thread id, correlation id). The same few values come back on
    /// every line, so the result is remembered; the memory is bounded by <see cref="MaxCachedFields"/> entries.
    /// </summary>
    public string? Field(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxCachedFieldLength) return Text(text);
        if (_fieldCache.TryGetValue(text, out var hit)) return hit;

        var result = Text(text) ?? "";
        if (Volatile.Read(ref _fieldCacheSize) < MaxCachedFields && _fieldCache.TryAdd(text, result))
            Interlocked.Increment(ref _fieldCacheSize);
        return result;
    }

    /// <summary>Replaces whole-word, case-insensitive occurrences without building a regex per call (user names are many).</summary>
    private static string ReplaceWord(string text, string word, string replacement)
    {
        var index = text.IndexOf(word, StringComparison.OrdinalIgnoreCase);
        if (index < 0) return text;

        StringBuilder? sb = null;
        var copied = 0;
        while (index >= 0)
        {
            var end = index + word.Length;
            if ((index == 0 || !IsWordChar(text[index - 1])) && (end == text.Length || !IsWordChar(text[end])))
            {
                sb ??= new StringBuilder(text.Length);
                sb.Append(text, copied, index - copied).Append(replacement);
                copied = end;
            }

            index = end >= text.Length ? -1 : text.IndexOf(word, end, StringComparison.OrdinalIgnoreCase);
        }

        return sb is null ? text : sb.Append(text, copied, text.Length - copied).ToString();
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Anonymizes free text. <paramref name="knownUser"/> is the entry's own user name: when "all users" is on it is
    /// replaced inside the text too, so the message cannot give away a name the Username field hides.
    /// </summary>
    public string? Text(string? text, string? knownUser = null)
    {
        if (string.IsNullOrEmpty(text)) return text;

        // Every step is isolated: a timeout in one rule skips only that rule, never the
        // e-mail/literal/user/IP masking after it, and is counted so the caller can warn
        // that the result may not be fully anonymized. Failing silently here would leave
        // exactly the values the user meant to hide in a result they believe is safe.
        var incomplete = false;

        foreach (var (rx, replacement) in _rules)
        {
            try { text = rx.Value!.Replace(text, replacement); }
            catch (RegexMatchTimeoutException) { incomplete = true; }
        }

        if (text.Contains('@'))
        {
            try { text = ReplaceMatches(EmailRx.Value!, text, _emailEvaluator); }
            catch (RegexMatchTimeoutException) { incomplete = true; }
        }

        foreach (var literal in _literals)
        {
            try { text = literal.Apply(text); }
            catch (RegexMatchTimeoutException) { incomplete = true; }
        }

        if (_usersRx is not null)
        {
            try { text = _usersRx.Apply(text); }
            catch (RegexMatchTimeoutException) { incomplete = true; }
        }

        if (_allUsers && !string.IsNullOrEmpty(knownUser) && !_userMap.ContainsKey(knownUser))
            text = ReplaceWord(text, knownUser, PseudonymForUser(knownUser));

        // An address needs a dot and a digit; skipping the regex for the many lines without them saves most of its cost.
        if ((_allIps || _ipMap.Count > 0) && text.Contains('.') && text.AsSpan().IndexOfAnyInRange('0', '9') >= 0)
        {
            try { text = ReplaceMatches(IpRx.Value!, text, _ipEvaluator); }
            catch (RegexMatchTimeoutException) { incomplete = true; }
        }

        if (incomplete) Interlocked.Increment(ref _incompleteTexts);
        return text;
    }

    /// <summary>Anonymizes a Username field.</summary>
    public string? User(string? user)
    {
        if (string.IsNullOrEmpty(user)) return user;
        if (_userMap.TryGetValue(user, out var listed)) return listed;
        return _allUsers ? PseudonymForUser(user) : Text(user);
    }

    /// <summary>Anonymizes an Environment field. Names like "alyrbacmegroup3001" embed the customer, so they follow the customers switch.</summary>
    public string? Environment(string? environment)
    {
        if (string.IsNullOrEmpty(environment)) return environment;
        if (!_allCompanies) return Text(environment);
        if (_dynamicEnvironments.TryGetValue(environment, out var known)) return known;
        return _dynamicEnvironments.GetOrAdd(environment,
            static (_, self) => $"environment-{Interlocked.Increment(ref self._environmentCounter)}", this);
    }

    /// <summary>Anonymizes a Company field.</summary>
    public string? Company(string? company)
    {
        if (string.IsNullOrEmpty(company)) return company;
        if (!_allCompanies) return Text(company);
        if (_customerMap.TryGetValue(company, out var listed)) return listed;
        if (_dynamicCompanies.TryGetValue(company, out var known)) return known;
        return _dynamicCompanies.GetOrAdd(company,
            static (_, self) => $"{self._customerLabel}-{Interlocked.Increment(ref self._companyCounter)}", this);
    }

    // The placeholder lookups below fast-path a hit and use a static factory with state:
    // a capturing lambda passed to GetOrAdd allocates a delegate on every call, hit or miss
    // (measured about 61 B per call), which at one call per field per line is real GC load.
    private string PseudonymForUser(string user)
    {
        if (_userMap.TryGetValue(user, out var listed)) return listed;
        if (_dynamicUsers.TryGetValue(user, out var known)) return known;
        return _dynamicUsers.GetOrAdd(user,
            static (_, self) => $"user-{Interlocked.Increment(ref self._userCounter)}", this);
    }

    private string EvaluateEmail(ReadOnlySpan<char> email)
    {
        if (_keepEmails is not null)
        {
            // Fail closed: a keepEmails timeout masks the address instead of keeping it.
            try { if (_keepEmails.Value!.IsMatch(email)) return email.ToString(); }
            catch (RegexMatchTimeoutException) { Interlocked.Increment(ref _incompleteTexts); }
        }
        if (_emailLookup.TryGetValue(email, out var known)) return known;
        return _emails.GetOrAdd(email.ToString(),
            static (_, self) => $"email-{Interlocked.Increment(ref self._emailCounter)}@example.test", this);
    }

    private string EvaluateIp(ReadOnlySpan<char> ip)
    {
        if (_ipMap.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(ip, out var mapped)) return mapped;
        if (!_allIps || ip.SequenceEqual("0.0.0.0") || ip.StartsWith("127.", StringComparison.Ordinal)) return ip.ToString();
        if (_ipLookup.TryGetValue(ip, out var known)) return known;

        return _dynamicIps.GetOrAdd(ip.ToString(), static (_, self) =>
        {
            var n = Interlocked.Increment(ref self._ipCounter) - 1;
            return string.Create(CultureInfo.InvariantCulture, $"10.255.{n / 250 % 250 + 1}.{n % 250 + 1}");
        }, this);
    }

    private delegate string SpanEvaluator(ReadOnlySpan<char> match);

    [ThreadStatic] private static StringBuilder? _scratch;

    /// <summary>
    /// <see cref="Regex.Replace(string, MatchEvaluator)"/> allocates a Match per hit and a delegate per call; this walks the
    /// matches without allocating and only builds a new string when something was actually replaced.
    /// </summary>
    private static string ReplaceMatches(Regex rx, string text, SpanEvaluator evaluate)
    {
        StringBuilder? sb = null;
        var copied = 0;
        foreach (var match in rx.EnumerateMatches(text))
        {
            sb ??= (_scratch ??= new StringBuilder()).Clear();
            sb.Append(text, copied, match.Index - copied).Append(evaluate(text.AsSpan(match.Index, match.Length)));
            copied = match.Index + match.Length;
        }

        return sb is null ? text : sb.Append(text, copied, text.Length - copied).ToString();
    }
}
