using System.Reflection;

namespace LogAnalyzer.Services.Cli;

/// <summary>
/// One verb of the command-line tool (<c>alyce-log &lt;name&gt; ...</c>). Adding a feature to the CLI means
/// writing one of these and listing it in <see cref="CliHost.Commands"/>; the host does the dispatch and the help.
/// </summary>
public interface ICliCommand
{
    /// <summary>The verb typed after the tool name.</summary>
    string Name { get; }

    /// <summary>One line for the command list in the general help.</summary>
    string Summary { get; }

    /// <summary>Runs the command with the arguments that follow its name.</summary>
    /// <returns>0 on success, 1 when the work was done but part of it failed, 2 for a usage or configuration error.</returns>
    int Run(string[] args, TextWriter stdout, TextWriter stderr);
}

/// <summary>The command-line entry point: picks the command and prints the general help and the version.</summary>
public static class CliHost
{
    public const string ToolName = "alyce-log";

    public static IReadOnlyList<ICliCommand> Commands { get; } = [new AnonymizeCommand()];

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length == 0)
        {
            stdout.WriteLine(GeneralHelp());
            return 2;
        }

        if (args[0] is "-h" or "--help" or "help")
        {
            // "help <command>" is the same as "<command> --help".
            if (args.Length > 1 && Find(args[1]) is { } topic) return topic.Run(["--help"], stdout, stderr);
            stdout.WriteLine(GeneralHelp());
            return 0;
        }

        if (args[0] is "-v" or "--version" or "version")
        {
            stdout.WriteLine($"{ToolName} {AppVersion.Display}");
            return 0;
        }

        if (Find(args[0]) is { } command) return command.Run(args[1..], stdout, stderr);

        stderr.WriteLine($"{ToolName}: unknown command \"{args[0]}\".");
        stderr.WriteLine(GeneralHelp());
        return 2;
    }

    private static ICliCommand? Find(string name) =>
        Commands.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static string GeneralHelp()
    {
        var width = Commands.Max(c => c.Name.Length);
        var list = string.Join(Environment.NewLine, Commands.Select(c => $"  {c.Name.PadRight(width)}  {c.Summary}"));
        return $"""
            {ToolName} — AlyCE Log Analyzer command line

            Usage:
              {ToolName} <command> [arguments]
              {ToolName} help <command>
              {ToolName} --version

            Commands:
            {list}

            Run "{ToolName} <command> --help" for the options of a command.
            """;
    }
}
