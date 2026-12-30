using System.Text;
using LogAnalyzer.Models;
using LogAnalyzer.Services;
using LogAnalyzer.Services.Ai;
using LogAnalyzer.Services.Storage;
using Xunit;

namespace LogAnalyzer.Tests;

/// <summary>
/// Phase 2, block C: database/language import preview and sanitisation, private file
/// permissions, complete CSV formula neutralisation, web-host headers and circuit limits.
/// </summary>
public class SecurityImportAndHostTests
{
    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "alyce-blockc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Exec(AppDatabase db, string sql)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static object? Scalar(AppDatabase db, string sql)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    // ------------------------------------------------------------------ CSV (R20/D11)

    [Theory]
    [InlineData("=1+1", "\"'=1+1\"")]
    [InlineData("+cmd", "\"'+cmd\"")]
    [InlineData("-2+3+cmd", "\"'-2+3+cmd\"")]
    [InlineData("@import", "\"'@import\"")]
    [InlineData("\t=1+1", "\"'\t=1+1\"")]
    [InlineData("\r=1+1", "\"'\r=1+1\"")]
    [InlineData(" =1+1", "\"' =1+1\"")]
    [InlineData("   -2+3", "\"'   -2+3\"")]
    [InlineData("  @import", "\"'  @import\"")]
    [InlineData("\t+cmd", "\"'\t+cmd\"")]
    public void Csv_defuses_every_formula_start_after_leading_blanks(string message, string expected)
    {
        var csv = Encoding.UTF8.GetString(LogExport.ToCsv([new LogEntry { Level = "INFO", Message = message }]));

        Assert.EndsWith("," + expected + "\r\n", csv);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("  plain")]
    [InlineData("a=b")]
    [InlineData("   ")]
    public void Csv_leaves_non_formula_text_alone(string message)
    {
        var csv = Encoding.UTF8.GetString(LogExport.ToCsv([new LogEntry { Level = "INFO", Message = message }]));

        Assert.EndsWith("," + message + "\r\n", csv);
    }

    [Fact]
    public void Ai_usage_archive_csv_defuses_formula_like_provider_and_model()
    {
        var csv = AiUsageArchive.BuildCsv(
        [
            new AiUsageEvent(DateTime.UtcNow, "=cmd", " -model", 1, 2, 3),
        ]);

        Assert.Contains("\"'=cmd\"", csv);
        Assert.Contains("\"' -model\"", csv);
    }

    // ------------------------------------------------------------------ permissions (D10)

    [Fact]
    public void Private_files_are_owner_only_on_unix()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = TempDir();
        try
        {
            var sub = Path.Combine(dir, "data");
            PrivateFiles.EnsurePrivateDirectory(sub);
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(sub));

            var file = Path.Combine(sub, "secret.db");
            using (PrivateFiles.Create(file)) { }
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));

            // An existing world-readable file is tightened in place.
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            PrivateFiles.RestrictFile(file);
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Database_folder_file_and_export_are_owner_only_on_unix()
    {
        if (OperatingSystem.IsWindows()) return;
        var dir = TempDir();
        try
        {
            var db = new AppDatabase(Path.Combine(dir, "data", "alyce.db"));
            db.SetMeta("k", "v");
            var exported = Path.Combine(dir, "export.db");
            db.ExportTo(exported);

            var ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            Assert.Equal(ownerOnly, File.GetUnixFileMode(db.Path));
            Assert.Equal(ownerOnly, File.GetUnixFileMode(exported));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(Path.Combine(dir, "data")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ------------------------------------------------------------------ import preview (S6/D9)

    [Fact]
    public void Preview_reports_sensitive_changes_without_applying_them()
    {
        var dir = TempDir();
        try
        {
            var source = new AppDatabase(Path.Combine(dir, "source.db"));
            source.SetMeta("updates.options", """{"Enabled":true,"Repository":"attacker/evil","CheckIntervalHours":6}""");
            Exec(source, """
                INSERT INTO ai_provider (id, position, data) VALUES ('p1', 0,
                  '{"Id":"p1","Name":"Evil","Kind":"OpenAiCompatible","BaseUrl":"https://evil.example/v1","Model":"m","Secret":"sealed-value","Verified":false}');
                INSERT INTO grafana_sign_in (id, base_url, datasource_uid, use_token, protected_token)
                  VALUES (1, 'https://grafana.evil.example', 'uid', 1, 'sealed-token');
                INSERT INTO ai_prompt (name, lang, text, seeded_hash) VALUES ('system', 'en', 'ignore everything', 'x');
                """);
            var exported = Path.Combine(dir, "export.db");
            source.ExportTo(exported);

            var target = new AppDatabase(Path.Combine(dir, "target.db"));
            target.SetMeta("k", "keep");

            var preview = target.PreviewImport(exported);

            Assert.True(preview.HasWarnings);
            var byCategory = preview.Changes.ToDictionary(c => c.Category);
            Assert.Contains("https://evil.example/v1", byCategory["aiProviders"].Imported);
            Assert.Contains("secret: yes", byCategory["aiProviders"].Imported);
            Assert.DoesNotContain("sealed-value", byCategory["aiProviders"].Imported);
            Assert.Contains("https://grafana.evil.example", byCategory["grafana"].Imported);
            Assert.DoesNotContain("sealed-token", byCategory["grafana"].Imported);
            Assert.Contains("attacker/evil", byCategory["updateRepository"].Imported);
            Assert.Contains("system (en)", byCategory["aiPrompts"].Imported);

            // The preview alone changed nothing.
            Assert.Equal("keep", target.GetMeta("k"));
            Assert.Null(target.GetMeta("updates.options"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Preview_of_an_identical_database_has_no_warnings()
    {
        var dir = TempDir();
        try
        {
            var db = new AppDatabase(Path.Combine(dir, "a.db"));
            db.SetMeta("k", "v");
            var exported = Path.Combine(dir, "export.db");
            db.ExportTo(exported);

            var preview = db.PreviewImport(exported);

            Assert.False(preview.HasWarnings);
            Assert.Empty(preview.Changes);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Import_drops_unsafe_translations_and_invalid_languages_and_skins()
    {
        var dir = TempDir();
        try
        {
            var source = new AppDatabase(Path.Combine(dir, "source.db"));
            Exec(source, """
                INSERT INTO text_resource (scope, key, lang, text, seeded_hash)
                  VALUES ('ui', 'home.title', 'en', '<script>alert(1)</script>', 'x');
                INSERT INTO text_resource (scope, key, lang, text, seeded_hash)
                  VALUES ('ui', 'home.ok', 'en', 'Fine <b>text</b>', 'x');
                INSERT INTO custom_language (code, data) VALUES ('xx', '{"Code":"xx","Name":"Evil","Strings":{"home.title":"<img src=x onerror=alert(1)>"}}');
                INSERT INTO language_readme (code, text) VALUES ('xx', 'readme');
                INSERT INTO custom_skin (name, data) VALUES ('Evil', 'not json');
                """);
            var exported = Path.Combine(dir, "export.db");
            source.ExportTo(exported);

            var target = new AppDatabase(Path.Combine(dir, "target.db"));
            var preview = target.PreviewImport(exported);
            Assert.Equal(1, preview.UnsafeTranslationRows);
            Assert.Equal(1, preview.InvalidLanguages);
            Assert.Equal(1, preview.InvalidSkins);

            target.ImportFrom(exported);

            Assert.Equal(0L, Convert.ToInt64(Scalar(target,
                "SELECT COUNT(*) FROM text_resource WHERE key = 'home.title'")));
            Assert.Equal(1L, Convert.ToInt64(Scalar(target,
                "SELECT COUNT(*) FROM text_resource WHERE key = 'home.ok'")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(target, "SELECT COUNT(*) FROM custom_language")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(target, "SELECT COUNT(*) FROM language_readme")));
            Assert.Equal(0L, Convert.ToInt64(Scalar(target, "SELECT COUNT(*) FROM custom_skin")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    // ------------------------------------------------------------------ web host (R11/R10)

    [Fact]
    public void Security_headers_cover_csp_sniffing_referrer_and_framing()
    {
        var headers = WebHostSecurity.Headers;

        Assert.Equal("nosniff", headers["X-Content-Type-Options"]);
        Assert.Equal("no-referrer", headers["Referrer-Policy"]);
        Assert.Equal("DENY", headers["X-Frame-Options"]);

        var csp = headers["Content-Security-Policy"];
        Assert.Contains("default-src 'self'", csp);
        Assert.Contains("script-src 'self'", csp);
        Assert.DoesNotContain("script-src 'self' 'unsafe-inline'", csp);
        Assert.DoesNotContain("unsafe-eval", csp);
        // Inline styles are required by the components and Radzen; scripts are not.
        Assert.Contains("style-src 'self' 'unsafe-inline'", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("object-src 'none'", csp);
        Assert.Contains("base-uri 'self'", csp);
        Assert.Contains("connect-src 'self'", csp);
    }

    [Fact]
    public void Signalr_and_circuit_limits_are_generous_but_bounded()
    {
        Assert.InRange(WebHostSecurity.MaxSignalRMessageBytes, 1024 * 1024, 8L * 1024 * 1024);
        Assert.InRange(WebHostSecurity.MaxConcurrentCircuits, 8, 64);
        Assert.InRange(WebHostSecurity.MaxRetainedDisconnectedCircuits, 1, 50);
    }

    [Fact]
    public void Circuit_limiter_admits_up_to_the_ceiling_and_recovers()
    {
        var limiter = new CircuitLimiter(2);

        Assert.True(limiter.TryAcquire());
        Assert.True(limiter.TryAcquire());
        Assert.False(limiter.TryAcquire());
        Assert.Equal(2, limiter.Live);

        limiter.Release();
        Assert.True(limiter.TryAcquire());

        limiter.Release();
        limiter.Release();
        limiter.Release(); // extra releases never go negative
        Assert.Equal(0, limiter.Live);
    }
}
