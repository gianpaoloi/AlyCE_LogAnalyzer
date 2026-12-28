# alyce-log: design notes and CLI-library decision

Context for anyone adding a command to `alyce-log` (project `LogAnalyzer.Cli`, logic in
`LogAnalyzer.Core/Services/Cli`). Read this before changing how arguments are parsed or how output looks.

## How it is built today

- `Program.cs` is one line: `CliHost.Run(args, Console.Out, Console.Error)`.
- `CliHost` keeps a registry of `ICliCommand` (`Name`, `Summary`, `Run`) and handles `help`, `<command> --help`,
  `--version` and unknown commands. `AnonymizeCommand` is the only command.
- Each command parses its own arguments (`AnonymizeOptions` throws `UsageException`, which becomes exit code 2).
- Exit codes: `0` ok, `1` some work item failed, `2` wrong arguments or rules (nothing was written).
- Output goes through the `TextWriter`s passed to `Run`, so tests drive the whole tool without a process.
- The tool ships inside the app packages, next to the app executable, and shares its .NET runtime; its version is
  read from the MAUI project, so it always equals the app's.

## Decision (2026-12): keep the hand-written parser for now

Libraries considered: **System.CommandLine**, **CommandLineParser**, **Spectre.Console**.

| Library | Verdict | Reason |
|---|---|---|
| System.CommandLine | **Adopt when a second command is added** | Official Microsoft library: sub-commands, generated help, validation, shell completion. Worth its weight once there are several commands; with one command it would only replace `CliHost` and `AnonymizeOptions`, which are small and tested. |
| CommandLineParser | Not preferred | Attribute-based and older; less convenient than System.CommandLine for typed sub-commands. |
| Spectre.Console | **Only for rich interactive output** | Tables, progress bars and colours. The tool targets scripts and CI, so default output must stay plain and parseable. Adds several DLLs to the install folder. |

Costs of adding a library: the CLI is published without trimming and merged into the app folder
(`LogAnalyzer.Maui/add-cli-to-publish.ps1`), so every new DLL grows the installation and the archives; and the exit
code rules and error messages are covered by tests and would have to be re-expressed in the library's model.

## Rules for new functionality

See also [`cli-roadmap.md`](cli-roadmap.md) for which UI features map to console commands and in what order.

1. **Adding the second command is the trigger to move to System.CommandLine.** Do the migration in the same
   change or just before it, not afterwards. `ICliCommand` is the seam: only `CliHost` and the per-command option
   parsing change; the engines (`LogAnonymizer`, ...) stay in `LogAnalyzer.Core` and keep their tests.
2. **Keep the contract when migrating:** the existing `anonymize` option names and short forms, exit codes
   0/1/2, "nothing is written when arguments or rules are invalid", and `alyce-log help` / `<command> --help`.
   `AnonymizeCommandTests` must pass unchanged apart from the harness.
3. **Spectre.Console is opt-in.** If it is added, use it only behind an explicit switch (for example
   `--progress`) or when output is an interactive terminal; never change the default plain output, and keep
   `-q/--quiet` meaning "errors only".
4. **New commands follow the same conventions:** logic in Core (testable through `CliHost.Run`), same exit codes,
   output through the injected writers, rules/config shared with the UI app where one exists, no UI.
5. **Check the package size** (installer and the Linux/macOS archives) after adding any dependency, and update
   README → Command line, QUICK-INFO (EN/IT/SQ) and CHANGELOG.
