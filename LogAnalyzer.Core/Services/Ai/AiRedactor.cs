using System.Text.RegularExpressions;

namespace LogAnalyzer.Services.Ai;

/// <summary>
/// Masks the values that most often leak out of logs before the text leaves the machine — to an AI
/// provider, or into a public feedback issue: e-mail and IP addresses, bearer/basic credentials,
/// cookies, "password=…" style pairs (quoted values included), credentials embedded in a URL, and
/// the recognisable shapes of common secrets (JWTs, <c>sk-</c> and other provider keys, GitHub
/// tokens, AWS/Google/Slack keys, PEM private keys). It is a best effort, not a guarantee: a secret
/// with no recognisable shape and no telling name next to it still passes, which is why the user
/// also reads the exact text before anything is sent.
/// </summary>
public static class AiRedactor
{
    // Names whose value is a secret wherever it appears: key=value, "key": "value", ?key=value.
    private const string SecretNames =
        "password|passwd|pwd|secret|client[_-]?secret|token|access[_-]?token|refresh[_-]?token|" +
        "id[_-]?token|api[_-]?key|apikey|authorization|private[_-]?key|session[_-]?id|connection[_-]?string";

    private static Regex Rx(string pattern) =>
        new(pattern, RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
            TimeSpan.FromSeconds(1));

    private static readonly (Regex Pattern, string Replacement)[] Rules =
    [
        // A PEM private key first, whole block: the base64 body alone would match nothing else.
        (Rx(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----"),
            "[private key]"),
        // A truncated PEM (header and body, no END line) still carries the key material.
        (Rx(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[A-Za-z0-9+/=\s]{40,}"),
            "[private key]"),
        // Credentials in a URL: scheme://user:password@host keeps scheme and host, drops userinfo.
        (Rx(@"(?i)\b([a-z][a-z0-9+.\-]*://)[^\s/@:]+(?::[^\s/@]*)?@"),
            "$1[redacted]@"),
        // Cookie headers carry session ids; mask the whole value to the end of the line.
        (Rx(@"(?i)\b(Set-Cookie|Cookie)(\s*:\s*)[^\r\n]+"),
            "$1$2[redacted]"),
        (Rx(@"(?i)\bBearer\s+[A-Za-z0-9\-._~+/]+=*"), "Bearer [redacted]"),
        (Rx(@"(?i)\bBasic\s+[A-Za-z0-9+/]{8,}={0,2}"), "Basic [redacted]"),
        // A bare JWT: header.payload.signature, the header base64url almost always starts eyJ.
        (Rx(@"\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\b"),
            "[jwt]"),
        // Provider keys with a known prefix, wherever they appear — not only after "key=".
        (Rx(@"\bsk-(?:ant-|proj-|live-|test-)?[A-Za-z0-9_\-]{16,}\b"), "[api key]"),
        (Rx(@"\b[rs]k_(?:live|test)_[A-Za-z0-9]{16,}\b"), "[api key]"),
        (Rx(@"\b(?:gh[pousr]_[A-Za-z0-9]{20,}|github_pat_[A-Za-z0-9_]{20,})\b"), "[github token]"),
        (Rx(@"\bAKIA[0-9A-Z]{16}\b"), "[aws key]"),
        (Rx(@"\bAIza[0-9A-Za-z_\-]{35}\b"), "[google key]"),
        (Rx(@"\bxox[baprs]-[A-Za-z0-9\-]{10,}\b"), "[slack token]"),
        // Quoted secret values first, so a password with spaces is masked whole, not to the
        // first space: "password": "my pass phrase", password='my pass phrase'.
        (Rx($@"(?i)(""?(?:{SecretNames})""?\s*[:=]\s*"")[^""]*("")"),
            "$1[redacted]$2"),
        (Rx($@"(?i)('?(?:{SecretNames})'?\s*[:=]\s*')[^']*(')"),
            "$1[redacted]$2"),
        // Keeps the name and separator ("password=", "\"token\": \"") and masks only the value.
        (Rx($@"(?i)(""?(?:{SecretNames})""?\s*[:=]\s*""?)[^\s"",;&}}]+"),
            "$1[redacted]"),
        (Rx(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}"), "[email]"),
        (Rx(@"\b(?:\d{1,3}\.){3}\d{1,3}\b"), "[ip]"),
    ];

    /// <summary>The masked text and how many values were masked.</summary>
    public static (string Text, int Replacements) Redact(string text)
    {
        var count = 0;
        var result = text;
        foreach (var (pattern, replacement) in Rules)
        {
            result = pattern.Replace(result, m =>
            {
                count++;
                return m.Result(replacement);
            });
        }

        return (result, count);
    }
}
