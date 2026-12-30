using System.IO.Compression;
using System.IO.Enumeration;
using System.Text;
using LogAnalyzer.Services.Storage;

namespace LogAnalyzer.Services.Cli;

/// <summary>
/// <c>ala anonymize</c>: anonymizes files, folders and ZIP archives. See <see cref="AnonymizeOptions"/> for the switches.
/// The rules are the app's own (<see cref="AnonymizerConfig"/>), so a file exported from the Config page works as it is.
/// </summary>
public sealed class AnonymizeCommand : ICliCommand
{
    /// <summary>Longest line rewritten, the same 8 MB ceiling the app loads with.</summary>
    internal const int MaxLineChars = 8 * 1024 * 1024;

    /// <summary>Most entries one ZIP may hold.</summary>
    internal const int MaxZipEntries = 100_000;

    /// <summary>
    /// Ceiling on the work one job may do: input read plus output written, decompressed where
    /// that applies, charged to one budget. Generous next to a real log bundle; it stops a ZIP
    /// bomb (or a replacement rule that expands every line) from turning into unbounded disk
    /// and CPU.
    /// </summary>
    internal const long MaxJobBytes = 16L * 1024 * 1024 * 1024;

    /// <summary>Largest rules file accepted; a real one is a few KB of JSON.</summary>
    internal const long MaxConfigBytes = 4L * 1024 * 1024;

    private sealed record Job(string Source, string RelativeName, string Destination);

    private sealed class Totals
    {
        public int Files, Failed, ZipEntriesCopied;
        public long Lines, Changed;

        /// <summary>Entries copied unchanged, by name: they still hold the original data.</summary>
        public readonly List<string> CopiedNames = new();

        /// <summary>Nested ZIPs copied unchanged: archives inside the "anonymized" archive.</summary>
        public readonly List<string> NestedZips = new();

        /// <summary>Entry names that had to be made safe or unique, as "old -> new".</summary>
        public readonly List<string> RenamedEntries = new();
    }

    /// <summary>A shared byte budget for one job, refused loudly once spent.</summary>
    internal sealed class ByteBudget(long maxBytes)
    {
        private long _spent;

        public void Consume(long bytes)
        {
            _spent += bytes;
            if (_spent > maxBytes)
                throw new InvalidDataException(
                    $"input/output expands past the {LoadEstimate.FormatBytes(maxBytes)} limit for one file");
        }

        /// <summary>Wraps an output stream so what is written is charged to this budget too.</summary>
        public Stream WrapOutput(Stream output) => new BudgetedWriteStream(output, this);
    }

    private sealed class BudgetedWriteStream(Stream inner, ByteBudget budget) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override void Write(byte[] buffer, int offset, int count)
        {
            budget.Consume(count);
            inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            budget.Consume(buffer.Length);
            inner.Write(buffer);
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    public string Name => "anonymize";

    public string Summary => "Replace e-mails, IPs, hosts, users and customers in log files, folders and ZIPs";

    public int Run(string[] args, TextWriter stdout, TextWriter stderr) => Execute(args, stdout, stderr);

    public static int Execute(string[] args, TextWriter stdout, TextWriter stderr)
    {
        AnonymizeOptions options;
        List<Job> jobs;
        LogAnonymizer anonymizer;
        try
        {
            options = AnonymizeOptions.Parse(args);
            if (options.Help) { stdout.WriteLine(Help); return 0; }

            anonymizer = BuildAnonymizer(options, stderr);
            jobs = Plan(options);
        }
        catch (Exception ex) when (ex is UsageException or ArgumentException or System.Text.Json.JsonException or IOException)
        {
            stderr.WriteLine($"{CliHost.ToolName}: {ex.Message}");
            return 2;
        }

        var totals = new Totals();
        var patterns = SplitPatterns(options.Include);
        foreach (var job in jobs)
        {
            if (options.DryRun)
            {
                if (!options.Quiet) stdout.WriteLine($"would anonymize {job.Source} -> {(options.InPlace ? "(in place)" : job.Destination)}");
                continue;
            }

            try
            {
                Process(job, options, anonymizer, patterns, totals, stdout);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                totals.Failed++;
                stderr.WriteLine($"{CliHost.ToolName}: {job.Source}: {ex.Message}");
            }
        }

        if (!options.Quiet)
        {
            stdout.WriteLine(options.DryRun
                ? $"Dry run: {jobs.Count} file(s) would be anonymized."
                : $"Done: {totals.Files} file(s), {totals.Lines:N0} lines, {totals.Changed:N0} changed" +
                  (totals.ZipEntriesCopied > 0 ? $", {totals.ZipEntriesCopied} ZIP entr{(totals.ZipEntriesCopied == 1 ? "y" : "ies")} copied unchanged (not matched by --include)" : "") +
                  (totals.Failed > 0 ? $", {totals.Failed} FAILED" : "") + ".");
        }

        if (!options.DryRun)
        {
            // Copied entries still hold the original data, so they are named, not just counted —
            // and on stderr even with --quiet, because "anonymized" output that quietly contains
            // clear text is exactly the failure this command exists to prevent.
            foreach (var name in totals.CopiedNames)
                stderr.WriteLine($"{CliHost.ToolName}: WARNING: ZIP entry '{name}' was copied unchanged " +
                                 "(not matched by --include) and still holds its original data.");
            foreach (var renamed in totals.RenamedEntries)
                stderr.WriteLine($"{CliHost.ToolName}: WARNING: ZIP entry name made safe: {renamed}");
        }

        if (!options.DryRun && anonymizer.IncompleteCount > 0)
        {
            // A rule timed out on some text: the output may still contain values it was
            // meant to hide, so it must not pass as fully anonymized.
            stderr.WriteLine($"{CliHost.ToolName}: WARNING: {anonymizer.IncompleteCount:N0} text(s) could not be fully anonymized " +
                             "(a regex rule timed out); the output may still contain values the rules were meant to hide.");
            return 1;
        }

        if (!options.DryRun && totals.NestedZips.Count > 0)
        {
            // A nested archive was not opened, let alone anonymized: the result must not pass as
            // clean, so this is a failure exit even though every file was written.
            stderr.WriteLine($"{CliHost.ToolName}: WARNING: {totals.NestedZips.Count} nested ZIP archive(s) " +
                             $"({string.Join(", ", totals.NestedZips)}) were copied unchanged and were NOT " +
                             "anonymized. Extract and anonymize them separately.");
            return 1;
        }

        return totals.Failed > 0 ? 1 : 0;
    }

    private static LogAnonymizer BuildAnonymizer(AnonymizeOptions options, TextWriter stderr)
    {
        AnonymizerConfig config;
        if (options.ConfigPath is not null)
        {
            if (!File.Exists(options.ConfigPath)) throw new UsageException($"Configuration file not found: {options.ConfigPath}");
            if (new FileInfo(options.ConfigPath).Length > MaxConfigBytes)
                throw new UsageException(
                    $"{options.ConfigPath} is larger than the {LoadEstimate.FormatBytes(MaxConfigBytes)} " +
                    "limit for a rules file.");
            try { config = AnonymizerConfig.Parse(File.ReadAllText(options.ConfigPath)); }
            catch (System.Text.Json.JsonException ex) { throw new UsageException($"{options.ConfigPath} is not a valid anonymizer configuration: {ex.Message}"); }
        }
        else if (options.UseAppConfig)
        {
            config = new AnonymizerSettings(new AppDatabase()).GetConfig();
        }
        else
        {
            config = new AnonymizerConfig();
            if (!options.Quiet)
                stderr.WriteLine("Note: no --config or --app-config, so only e-mail addresses and IPv4 addresses are replaced. " +
                                 "Hostnames, user names and customer names need rules.");
        }

        if (options.KeepIps) config.ReplaceAllIps = false;
        // The Config page's per-category "replace all" switch off: exact whole-word matches only.
        if (options.ExactLiterals)
            foreach (var category in config.Literals.Keys) config.ReplaceAllLiterals[category] = false;
        return LogAnonymizer.Create(config);
    }

    private static string[] SplitPatterns(string include) =>
        include.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool Matches(string fileName, string[] patterns) =>
        patterns.Any(p => FileSystemName.MatchesSimpleExpression(p, fileName, ignoreCase: true));

    private static bool IsUnder(string path, string folder)
    {
        var prefix = Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>Resolves every input to concrete files and decides where each result goes, before anything is written.</summary>
    private static List<Job> Plan(AnonymizeOptions options)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var patterns = SplitPatterns(options.Include);
        var enumeration = new EnumerationOptions { RecurseSubdirectories = options.Recursive, IgnoreInaccessible = true };
        var outputRoot = options.Output is null ? null : Path.GetFullPath(options.Output);

        // A single explicitly named file may go to a file name; anything else needs a folder.
        var singleFile = options.Inputs.Count == 1 && File.Exists(options.Inputs[0]);
        var outputIsFile = options.Output is not null && singleFile && !Directory.Exists(options.Output)
                           && !options.Output.EndsWith('/') && !options.Output.EndsWith('\\');

        var sources = new List<(string Full, string Relative, bool Explicit)>();
        foreach (var input in options.Inputs)
        {
            if (Directory.Exists(input))
            {
                var root = Path.GetFullPath(input);
                foreach (var file in Directory.EnumerateFiles(root, "*", enumeration))
                {
                    var name = Path.GetFileName(file);
                    var stem = Path.GetFileNameWithoutExtension(name);
                    // Results of an earlier run sit next to their sources; do not anonymize them again.
                    if (!options.InPlace && stem.EndsWith(options.Suffix, comparison)) continue;
                    if (!Matches(name, patterns)) continue;
                    if (outputRoot is not null && IsUnder(file, outputRoot)) continue;
                    sources.Add((file, Path.GetRelativePath(root, file), false));
                }
            }
            else if (File.Exists(input))
            {
                var full = Path.GetFullPath(input);
                sources.Add((full, Path.GetFileName(full), true));
            }
            else if (input.AsSpan().IndexOfAny('*', '?') >= 0)
            {
                var dir = Path.GetDirectoryName(input);
                var folder = Path.GetFullPath(string.IsNullOrEmpty(dir) ? "." : dir);
                if (!Directory.Exists(folder)) throw new UsageException($"Folder not found: {folder}");
                var pattern = Path.GetFileName(input);
                var before = sources.Count;
                foreach (var file in Directory.EnumerateFiles(folder, pattern, enumeration))
                {
                    var stem = Path.GetFileNameWithoutExtension(file);
                    if (!options.InPlace && stem.EndsWith(options.Suffix, comparison)) continue;
                    if (outputRoot is not null && IsUnder(file, outputRoot)) continue;
                    sources.Add((file, Path.GetRelativePath(folder, file), true));
                }

                if (sources.Count == before) throw new UsageException($"No file matches \"{input}\".");
            }
            else
            {
                throw new UsageException($"Not found: {input}");
            }
        }

        var unique = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var jobs = new List<Job>();
        foreach (var (full, relative, _) in sources)
        {
            if (!unique.Add(full)) continue;

            string destination;
            if (options.InPlace) destination = full;
            else if (outputIsFile) destination = outputRoot!;
            else if (outputRoot is not null) destination = Path.Combine(outputRoot, relative);
            else
            {
                var dir = Path.GetDirectoryName(full)!;
                destination = Path.Combine(dir, Path.GetFileNameWithoutExtension(full) + options.Suffix + Path.GetExtension(full));
            }

            jobs.Add(new Job(full, relative, destination));
        }

        if (jobs.Count == 0) throw new UsageException("Nothing to anonymize: no file matches the inputs and --include.");

        var problems = new List<string>();
        var destinations = new Dictionary<string, string>(unique.Comparer);
        foreach (var job in jobs)
        {
            if (!options.InPlace)
            {
                if (string.Equals(job.Source, job.Destination, comparison))
                    problems.Add($"{job.Source}: the output would overwrite the source (use --in-place to do that on purpose).");
                else if (destinations.TryGetValue(job.Destination, out var other))
                    problems.Add($"{job.Source} and {other} would both be written to {job.Destination}.");
                else if (File.Exists(job.Destination) && !options.Force)
                    problems.Add($"{job.Destination} already exists (use --force to overwrite it).");
            }

            destinations.TryAdd(job.Destination, job.Source);
        }

        if (problems.Count > 0) throw new UsageException(string.Join(Environment.NewLine, problems));
        return jobs;
    }

    private static void Process(Job job, AnonymizeOptions options, LogAnonymizer anonymizer, string[] patterns, Totals totals, TextWriter stdout)
    {
        var destDir = Path.GetDirectoryName(job.Destination);
        if (!string.IsNullOrEmpty(destDir)) Directory.CreateDirectory(destDir);

        // Written beside the target and moved over it at the end, so a failure never leaves a half-written log
        // and an in-place run never loses the original.
        var temp = job.Destination + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        long lines = 0, changed = 0;
        var copied = 0;
        try
        {
            if (job.Source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                (lines, changed, copied) = RewriteZip(job.Source, temp, anonymizer, patterns, totals);
            else
            {
                using var input = File.OpenRead(job.Source);
                using var output = File.Create(temp);
                (lines, changed) = RewriteText(input, output, anonymizer, new ByteBudget(MaxJobBytes));
            }

            if (options.InPlace && options.Backup) File.Replace(temp, job.Destination, job.Destination + ".bak");
            else File.Move(temp, job.Destination, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }

        totals.Files++;
        totals.Lines += lines;
        totals.Changed += changed;
        totals.ZipEntriesCopied += copied;
        if (!options.Quiet)
            stdout.WriteLine($"{job.Source} -> {(options.InPlace ? "(in place)" : job.Destination)}: {lines:N0} lines, {changed:N0} changed");
    }

    private static (long Lines, long Changed, int Copied) RewriteZip(
        string source, string target, LogAnonymizer anonymizer, string[] patterns, Totals totals)
    {
        long lines = 0, changed = 0;
        var copied = 0;
        var budget = new ByteBudget(MaxJobBytes);
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var archive = ZipFile.OpenRead(source);
        if (archive.Entries.Count > MaxZipEntries)
            throw new InvalidDataException(
                $"the ZIP holds {archive.Entries.Count:N0} entries, over the {MaxZipEntries:N0} limit");

        using var file = File.Create(target);
        using var result = new ZipArchive(file, ZipArchiveMode.Create);
        foreach (var entry in archive.Entries)
        {
            var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            var safeName = SafeEntryName(entry.FullName, isDirectory);
            if (safeName is null)
            {
                // Nothing usable is left of the name ("../", "/"): the entry is not carried over,
                // and saying so beats silently dropping or silently keeping a traversal name.
                totals.RenamedEntries.Add($"'{entry.FullName}' -> (dropped: no safe name)");
                continue;
            }

            if (!usedNames.Add(safeName))
            {
                if (isDirectory) continue;   // a repeated folder entry carries no data
                var unique = UniqueEntryName(safeName, usedNames);
                totals.RenamedEntries.Add($"'{entry.FullName}' -> '{unique}' (duplicate name)");
                safeName = unique;
            }
            else if (!string.Equals(safeName, entry.FullName, StringComparison.Ordinal))
            {
                totals.RenamedEntries.Add($"'{entry.FullName}' -> '{safeName}'");
            }

            var created = result.CreateEntry(safeName, CompressionLevel.Optimal);
            created.LastWriteTime = entry.LastWriteTime;
            if (isDirectory) continue;

            using var input = entry.Open();
            using var output = created.Open();
            if (Matches(Path.GetFileName(entry.FullName), patterns) &&
                !entry.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var (l, c) = RewriteText(input, output, anonymizer, budget);
                lines += l;
                changed += c;
            }
            else
            {
                CopyBudgeted(input, output, budget);
                copied++;
                totals.CopiedNames.Add(entry.FullName);
                if (entry.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    totals.NestedZips.Add(entry.FullName);
            }
        }

        return (lines, changed, copied);
    }

    /// <summary>
    /// Makes an entry name safe to carry into the output archive: no parent-directory segments, no
    /// absolute or drive-letter paths, no backslash separators, no alternate-data-stream colons.
    /// The app never extracts ZIPs to disk, but the archive it produces may be extracted by a tool
    /// that trusts names — and an "anonymized" file looks trustworthy. Returns null when nothing
    /// usable remains.
    /// </summary>
    internal static string? SafeEntryName(string fullName, bool isDirectory)
    {
        var segments = fullName.Replace('\\', '/').Split('/')
            .Where(segment => segment.Length > 0 && segment != "." && segment != "..")
            .Select(segment => segment.Replace(':', '_'))
            .ToList();
        if (segments.Count == 0) return null;
        var name = string.Join('/', segments);
        return isDirectory ? name + "/" : name;
    }

    /// <summary>The first free "name (2).ext" variant of a duplicate entry name, and claims it.</summary>
    private static string UniqueEntryName(string name, HashSet<string> usedNames)
    {
        var slash = name.LastIndexOf('/');
        var dot = name.LastIndexOf('.');
        var stem = dot > slash ? name[..dot] : name;
        var extension = dot > slash ? name[dot..] : "";
        for (var n = 2; ; n++)
        {
            var candidate = $"{stem} ({n}){extension}";
            if (usedNames.Add(candidate)) return candidate;
        }
    }

    /// <summary>Copies one entry unchanged, charged against the job's byte budget.</summary>
    private static void CopyBudgeted(Stream input, Stream output, ByteBudget budget)
    {
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            budget.Consume(read);
            output.Write(buffer, 0, read);
        }
    }

    /// <summary>
    /// Anonymizes a text stream line by line. The encoding (including a byte-order mark) and each line's own
    /// ending (LF, CRLF, or none on the last line) are kept, so the output differs from the input only where a value was replaced.
    /// </summary>
    internal static (long Lines, long Changed) RewriteText(
        Stream input, Stream output, LogAnonymizer anonymizer, ByteBudget? budget = null)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
        reader.Peek(); // The encoding is only known once the first bytes were read.
        // Written bytes are charged to the same budget as read ones: a replacement rule can
        // expand a line, and the disk ceiling has to hold for the output too.
        using var writer = new StreamWriter(
            budget?.WrapOutput(output) ?? output, reader.CurrentEncoding, bufferSize: 1 << 16);

        long lines = 0, changed = 0;
        var pending = new StringBuilder();
        var buffer = new char[1 << 15];

        void Emit(string ending)
        {
            var line = pending.ToString();
            pending.Clear();
            var cr = line.EndsWith('\r');
            var body = cr ? line[..^1] : line;
            var rewritten = anonymizer.Text(body) ?? body;
            lines++;
            if (rewritten != body) changed++;
            writer.Write(rewritten);
            if (cr) writer.Write('\r');
            writer.Write(ending);
        }

        int read;
        while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
        {
            budget?.Consume(read);
            var rest = buffer.AsSpan(0, read);
            int newline;
            while ((newline = rest.IndexOf('\n')) >= 0)
            {
                pending.Append(rest[..newline]);
                Emit("\n");
                rest = rest[(newline + 1)..];
            }

            pending.Append(rest);

            // A line with no end in sight is refused, not buffered whole: an entry decompressed
            // without a single newline would otherwise be held entire in memory.
            if (pending.Length > MaxLineChars)
                throw new InvalidDataException(
                    $"a line longer than {MaxLineChars / (1024 * 1024)} MB was refused");
        }

        if (pending.Length > 0) Emit("");
        writer.Flush();
        return (lines, changed);
    }

    public static readonly string Help = $"""
        {CliHost.ToolName} anonymize — anonymize log files from the command line (no UI)

        Usage:
          {CliHost.ToolName} anonymize <file|folder|wildcard>... [options]

        Inputs:
          A file, a folder (its files matching --include) or a wildcard such as logs\*.log.
          ZIP archives are rewritten as ZIP: every matching entry inside is anonymized.

        Where the result goes (pick one; the default never touches the source):
          (default)           next to each source as <name>.anonymized<ext>
          -o, --output <p>    a file name (single input file) or a folder (the folder structure
                              below an input folder is kept)
              --in-place      overwrite the source files
              --backup        with --in-place, keep the original as <name>.bak
              --suffix <s>    replace ".anonymized" in the default naming
          -f, --force         overwrite outputs that already exist

        Rules (the same engine and JSON format as the app's Config page):
          -c, --config <file>   rules file: literals, users, ips, regex, keepEmails
              --app-config      use the rules saved in the app
              --keep-ips        do not replace IPs, except the ones listed in the rules
              --exact-literals  literals match whole words, case-sensitive, instead of every occurrence
                                (the Config page's "replace all" switch turned off)
          The file is the JSON the Config page edits; the page's text can be pasted into a file as it is.
          Without --config or --app-config, only e-mail addresses and IPv4 addresses are replaced.

        Selection and output:
          -r, --recursive     also take the files of sub-folders
              --include <l>   file names to take from folders and inside ZIPs, ';' separated
                              (default: {AnonymizeOptions.DefaultInclude}); files named directly are always taken
          -n, --dry-run       list what would be done and write nothing
          -q, --quiet         only print errors
          -h, --help          this text

        The same value always gets the same stand-in across all files of one run, so the logs stay correlatable.
        ZIP entries not matched by --include are copied unchanged and named in a warning; nested ZIP
        archives are not opened, are named in a warning, and make the exit code 1. Entry names are
        made safe (no "..", absolute or duplicate names); every rename is reported.
        Exit code: 0 ok, 1 some file failed or a nested ZIP was copied, 2 bad arguments or configuration (nothing was written).

        Examples:
          {CliHost.ToolName} anonymize app.log
          {CliHost.ToolName} anonymize app.log -o clean\app.log -c rules.json
          {CliHost.ToolName} anonymize C:\logs -r -o C:\clean --app-config
          {CliHost.ToolName} anonymize C:\logs\*.log --in-place --backup -c rules.json
        """;
}
