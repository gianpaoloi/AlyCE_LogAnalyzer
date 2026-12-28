using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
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
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(2);

    private static readonly Regex EmailRx = new(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, MatchTimeout);

    private static readonly Regex IpRx = new(
        @"(?<![\d.])(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)(?!\.?\d)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant, MatchTimeout);

    private readonly List<(Regex Rx, string Replacement)> _rules = new();
    private readonly Regex? _keepEmails;
    private readonly List<(Regex Rx, Dictionary<string, string> Map)> _literals = new();
    private readonly bool _allUsers;
    private readonly bool _allIps;
    private readonly Regex? _usersRx;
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
        foreach (var rule in config.Regex)
        {
            try { _rules.Add((new Regex(rule.Pattern, RegexOptions.CultureInvariant, MatchTimeout), rule.Replacement)); }
            catch (ArgumentException ex) { throw new ArgumentException($"Invalid regex \"{rule.Pattern}\": {ex.Message}", ex); }
        }

        if (config.KeepEmails is { } keep)
        {
            try { _keepEmails = new Regex(keep, RegexOptions.CultureInvariant, MatchTimeout); }
            catch (ArgumentException ex) { throw new ArgumentException($"Invalid keepEmails regex: {ex.Message}", ex); }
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

            _literals.Add((BuildAlternation(distinct, ignoreCase: replaceAll, wholeWord: !replaceAll), map));
        }

        _allUsers = config.ReplaceAllUsers;
        var users = config.Users.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        for (var i = 0; i < users.Count; i++) _userMap[users[i]] = $"user-{i + 1}";
        _userCounter = users.Count;
        if (users.Count > 0) _usersRx = BuildAlternation(users, ignoreCase: true, wholeWord: true);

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

    private static Regex BuildAlternation(IEnumerable<string> values, bool ignoreCase, bool wholeWord)
    {
        // Longest first, so a value that contains another one wins over it.
        var body = string.Join("|", values.OrderByDescending(v => v.Length).Select(Regex.Escape));
        var pattern = wholeWord ? $@"(?<!\w)(?:{body})(?!\w)" : $"(?:{body})";
        var options = RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None);
        return new Regex(pattern, options, MatchTimeout);
    }

    /// <summary>
    /// Anonymizes free text. <paramref name="knownUser"/> is the entry's own user name: when "all users" is on it is
    /// replaced inside the text too, so the message cannot give away a name the Username field hides.
    /// </summary>
    public string? Text(string? text, string? knownUser = null)
    {
        if (string.IsNullOrEmpty(text)) return text;

        try
        {
            foreach (var (rx, replacement) in _rules) text = rx.Replace(text, replacement);

            if (text.Contains('@')) text = EmailRx.Replace(text, EvaluateEmail);

            foreach (var (rx, map) in _literals)
                text = rx.Replace(text, m => map.TryGetValue(m.Value, out var stand) ? stand : m.Value);

            if (_usersRx is not null)
                text = _usersRx.Replace(text, m => _userMap.TryGetValue(m.Value, out var stand) ? stand : m.Value);

            if (_allUsers && !string.IsNullOrEmpty(knownUser) && !_userMap.ContainsKey(knownUser)
                && text.Contains(knownUser, StringComparison.OrdinalIgnoreCase))
            {
                text = Regex.Replace(text, $@"(?<!\w){Regex.Escape(knownUser)}(?!\w)", PseudonymForUser(knownUser),
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MatchTimeout);
            }

            if (_allIps || _ipMap.Count > 0) text = IpRx.Replace(text, EvaluateIp);
        }
        catch (RegexMatchTimeoutException)
        {
            // A pathological custom pattern must not stall the load; the text keeps whatever was applied before it.
        }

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
        return _dynamicEnvironments.GetOrAdd(environment, _ => $"environment-{Interlocked.Increment(ref _environmentCounter)}");
    }

    /// <summary>Anonymizes a Company field.</summary>
    public string? Company(string? company)
    {
        if (string.IsNullOrEmpty(company)) return company;
        if (!_allCompanies) return Text(company);
        if (_customerMap.TryGetValue(company, out var listed)) return listed;
        return _dynamicCompanies.GetOrAdd(company, _ => $"{_customerLabel}-{Interlocked.Increment(ref _companyCounter)}");
    }

    private string PseudonymForUser(string user) =>
        _userMap.TryGetValue(user, out var listed)
            ? listed
            : _dynamicUsers.GetOrAdd(user, _ => $"user-{Interlocked.Increment(ref _userCounter)}");

    private string EvaluateEmail(Match match)
    {
        if (_keepEmails is not null && _keepEmails.IsMatch(match.Value)) return match.Value;
        return _emails.GetOrAdd(match.Value, _ => $"email-{Interlocked.Increment(ref _emailCounter)}@example.test");
    }

    private string EvaluateIp(Match match)
    {
        var ip = match.Value;
        if (_ipMap.TryGetValue(ip, out var mapped)) return mapped;
        if (!_allIps || ip == "0.0.0.0" || ip.StartsWith("127.", StringComparison.Ordinal)) return ip;

        return _dynamicIps.GetOrAdd(ip, _ =>
        {
            var n = Interlocked.Increment(ref _ipCounter) - 1;
            return string.Create(CultureInfo.InvariantCulture, $"10.255.{n / 250 % 250 + 1}.{n % 250 + 1}");
        });
    }
}
