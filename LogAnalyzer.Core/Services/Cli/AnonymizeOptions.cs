namespace LogAnalyzer.Services.Cli;

/// <summary>The command line was wrong; the message says how. Mapped to exit code 2.</summary>
public sealed class UsageException(string message) : Exception(message);

/// <summary>What <c>anonymize</c> was asked to do, parsed from its command-line arguments.</summary>
public sealed class AnonymizeOptions
{
    public const string DefaultInclude = "*.log;*.log.*;*.txt;*.xml;*.json;*.jsonl;*.zip";
    public const string DefaultSuffix = ".anonymized";

    public List<string> Inputs { get; } = new();
    public bool Recursive { get; set; }
    public string Include { get; set; } = DefaultInclude;
    public string? Output { get; set; }
    public bool InPlace { get; set; }
    public bool Backup { get; set; }
    public string Suffix { get; set; } = DefaultSuffix;
    public bool Force { get; set; }
    public string? ConfigPath { get; set; }
    public bool UseAppConfig { get; set; }
    public bool KeepIps { get; set; }
    public bool ExactLiterals { get; set; }
    public bool DryRun { get; set; }
    public bool Quiet { get; set; }
    public bool Help { get; set; }

    /// <exception cref="UsageException">An argument is unknown, misses its value, or the combination makes no sense.</exception>
    public static AnonymizeOptions Parse(IReadOnlyList<string> args)
    {
        var o = new AnonymizeOptions();
        var onlyInputs = false;

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (onlyInputs || arg.Length == 0 || arg[0] != '-' || arg == "-")
            {
                o.Inputs.Add(arg);
                continue;
            }

            if (arg == "--") { onlyInputs = true; continue; }

            // "--name=value" and "--name value" are both accepted.
            string name = arg, inline = null!;
            var eq = arg.StartsWith("--", StringComparison.Ordinal) ? arg.IndexOf('=') : -1;
            if (eq > 0) { name = arg[..eq]; inline = arg[(eq + 1)..]; }

            string Value()
            {
                if (inline is not null) return inline;
                if (i + 1 >= args.Count) throw new UsageException($"{name} needs a value.");
                return args[++i];
            }

            void NoValue()
            {
                if (inline is not null) throw new UsageException($"{name} does not take a value.");
            }

            switch (name)
            {
                case "-h" or "--help": NoValue(); o.Help = true; break;
                case "-r" or "--recursive": NoValue(); o.Recursive = true; break;
                case "--include": o.Include = Value(); break;
                case "-o" or "--output": o.Output = Value(); break;
                case "--in-place": NoValue(); o.InPlace = true; break;
                case "--backup": NoValue(); o.Backup = true; break;
                case "--suffix": o.Suffix = Value(); break;
                case "-f" or "--force": NoValue(); o.Force = true; break;
                case "-c" or "--config": o.ConfigPath = Value(); break;
                case "--app-config": NoValue(); o.UseAppConfig = true; break;
                case "--keep-ips": NoValue(); o.KeepIps = true; break;
                case "--exact-literals": NoValue(); o.ExactLiterals = true; break;
                case "-n" or "--dry-run": NoValue(); o.DryRun = true; break;
                case "-q" or "--quiet": NoValue(); o.Quiet = true; break;
                default: throw new UsageException($"Unknown option {name}. Run with --help for the list.");
            }
        }

        if (o.Help) return o;

        if (o.Inputs.Count == 0) throw new UsageException("Give at least one file, folder or wildcard to anonymize.");
        if (o.InPlace && o.Output is not null) throw new UsageException("--in-place and --output cannot be combined.");
        if (o.Backup && !o.InPlace) throw new UsageException("--backup only makes sense with --in-place.");
        if (o.ConfigPath is not null && o.UseAppConfig) throw new UsageException("--config and --app-config cannot be combined.");
        if (string.IsNullOrWhiteSpace(o.Include)) throw new UsageException("--include needs at least one pattern.");
        if (string.IsNullOrEmpty(o.Suffix)) throw new UsageException("--suffix cannot be empty: the output would overwrite the source.");
        if (o.Suffix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new UsageException("--suffix contains characters that are not valid in a file name.");
        return o;
    }
}
