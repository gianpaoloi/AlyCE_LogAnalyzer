# ala: roadmap for UI-equivalent features (analysis)

Companion to [`cli-design.md`](cli-design.md). Question analysed (2026-12): can the console tool offer
functionality similar to the MAUI/Blazor UI, using Spectre.Console? This is a feasibility analysis, not code:
nothing here is implemented yet except `anonymize`.

## Verdict

Yes for almost all analysis features. The engine is already in `LogAnalyzer.Core` (`LogStore.Query/QueryAsync`
with `LogFilter`, `LogStore.Triage`, `LogExport`, `LogWatcher`, `NetworkLogListener`, `LiveEntryBuffer`, the
parsers, `AiRedactor`). Spectre.Console covers tables, bar charts, selection prompts, progress bars and `Live`
displays; it does not reproduce the graphical layout of the Blazor pages.

## Feature map

| UI area | Console equivalent | Fit | Notes |
|---|---|---|---|
| Home / statistics | `stats <file>`: tables and `BarChart` | Good | SVG charts become text bars. |
| Explorer (filters, search) | `query <file> --level ERROR --text ...` printing a table | Good for one-shot; limited interactive | Interactive paging/navigation needs `Live` + key handling, in practice a real TUI. |
| Triage (groups by signature) | `triage <file>`: table sorted by count; drill-down with `SelectionPrompt` | Good | Uses `MessageNormalizer` signatures via `LogStore.Triage`. |
| Live / Network watch | `tail <file>` / `listen`: `AnsiConsole.Live` fed by `LiveEntryBuffer` | Very good | Most natural use of Spectre. |
| Export | `export <file> --format ...` using `LogExport` | Good | Plain command. |
| Grafana import | `import-grafana ...` | Good | Credentials from an environment variable or prompt, never on the command line in clear. |
| AI / Triage → Explain | `explain ...` | Good | Reuse `AiRedactor`; the "preview before sending" becomes an explicit confirmation (and `--yes` for scripts). |
| Config, skins, languages, Feedback, Resources | Not worth it | Poor | Graphical screens. At most `config get/set` for rules shared with the app. |

## Constraints to respect

- **Logic lives in `.razor` pages today** (Explorer ~750 lines, Live ~515, Triage ~380). Extract what a command
  needs into Core services first, then have both the page and the command use it (keeps both hosts identical).
- **`LogStore` loads the dataset in memory.** Same limits as the app; see `benchmarks.md` for costs by file size.
- **Non-interactive environments (CI, pipes):** default output stays plain and parseable (see `cli-design.md`
  rule 3). Spectre rendering and prompts only when the output is an interactive terminal or behind an explicit flag
  (`--progress`, `--interactive`). Provide `--format json|table|plain` where output may be consumed by scripts.
- **Privacy:** anything sending text to an AI provider keeps the app's rules: redaction through `AiRedactor` and
  an explicit confirmation before sending.
- **Package size:** Spectre.Console adds DLLs to the install folder and the Linux/macOS archives; measure after
  adding it (the CLI is untrimmed and merged into the app folder by `add-cli-to-publish.ps1`).
- **Same rules as the UI:** rules/config files shared with the app (e.g. the Config page JSON for anonymize)
  must keep one format; do not invent a CLI-only variant.

## Suggested order

1. Move to System.CommandLine when the second command is added (decision in `cli-design.md`).
2. Non-interactive commands printing to stdout: `stats`, `query`, `triage`, `export` (tables by default,
   `--format json` for scripts).
3. `tail` / `listen` with Spectre `Live`, opt-in.
4. A full interactive TUI only if there is real demand.
5. Optional first spike: `ala triage <file>` with Spectre, to measure package size and rendering before
   committing to the dependency.

## Cross-platform notes for an interactive TUI (Windows, Linux, macOS)

Not tested yet: nothing interactive exists today. Spectre.Console and .NET are cross-platform and use standard ANSI
sequences, so the same TUI is expected to run on all three; the points below are what to handle.

- **Works everywhere:** tables, colours, `Live`, progress, `SelectionPrompt`, `Console.ReadKey` (handled by .NET on
  Unix too). The Linux (x64) and macOS (arm64/x64) archives are self-contained, so no runtime install is needed;
  the tool starts with `./ala` from the extracted folder.
- **Terminal quality:** on Windows prefer Windows Terminal; the legacy `conhost` renders colours/Unicode worse.
  Spectre detects colour and Unicode support; with `TERM=dumb`, redirected output or CI it must fall back to plain
  output.
- **Keys:** Ctrl+C, function keys and Alt+arrows differ between Terminal.app, iTerm2 and Linux terminals. Use only
  simple keys (arrows, Enter, Esc, letters) and always show the key help on screen.
- **Size and width:** handle terminal resize and wide characters (emoji, CJK); the width comes from `ioctl` on Unix.
- **Redirected input:** `ReadKey` throws when stdin is not a terminal. Check `Console.IsInputRedirected` (and
  `IsOutputRedirected`) before starting any interactive mode, and fail with exit code 2 and a clear message.
- **Testing:** use Spectre's `TestConsole` for unit tests; run the real thing by hand on one Linux and one macOS
  terminal (the CI `test-macos` job is manual and has no real terminal). State the supported terminals in the
  README when a TUI ships.
- **Cost/risk:** a fully interactive TUI is far more expensive to keep identical across platforms than commands
  that print and exit, which is why it comes last in the order above.

## Decision: tool name `ala` (formerly `alyce-log`)

Decided: the executable is renamed from `alyce-log` to `ala` (AlyCE Log Analyzer). The rest of this document uses `ala`; the code and other docs listed below still have to be moved over.

| | `alyce-log` (today) | `ala` |
|---|---|---|
| Typing | Long for daily use | Short |
| Recognisability | Clearly tied to the product | Cryptic on its own; needs the docs |
| Collisions | Unlikely | A three-letter name is more likely to clash with an existing command or alias on a user's PATH. Check `where ala` / `which ala` on Windows, Linux and macOS before choosing |
| Consistency | Matches `alyce-log.cmd`, wrapper and docs already shipped | Everything below has to change |

What a rename touches (all small, but must move together):
- `LogAnalyzer.Cli.csproj` `AssemblyName`, and `CliHost.ToolName` (help and usage text print it).
- `packaging/alyce-log` wrapper and its `.gitattributes` entry, the `cli/alyce-log` path in `build-web-archives.ps1`.
- `add-cli-to-publish.ps1` (merge rule `alyce-log.*`, the smoke test), `create-portable-zip.ps1` (`alyce-log.cmd` and its README text), `create-release-package.ps1`.
- `release.yml` (step 7a/7b, release-notes text), `ci.yml` smoke test.
- `setup.iss` is not tied to the name (the PATH entry is the install folder), but check the task text.
- README, QUICK-INFO (EN/IT/SQ), `docs/release-notes-linux-macos.md`, `docs/esecuzione-linux-macos.md`, CHANGELOG, `copilot-instructions.md`, these design docs.
- Tests that assert the tool name in help output.

Recommended approach if renamed: make `ala` the primary name and keep `alyce-log` as a compatibility alias for at least
one release (a second `.cmd`/wrapper that forwards to `ala`, or a second apphost), so existing scripts do not break, and
note the rename in the CHANGELOG. Because nothing has been released with the CLI yet, the cheapest moment to decide is
**before the first release that ships it**; after that, an alias is needed.

## Per-command checklist

- Engine/logic in Core, testable through `CliHost.Run` with injected writers.
- Exit codes 0/1/2 as in `cli-design.md`; nothing written on invalid arguments.
- Plain output by default; rich output opt-in; `-q/--quiet` keeps meaning "errors only".
- Docs updated: README → Command line, QUICK-INFO (EN/IT/SQ), CHANGELOG.
