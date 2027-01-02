# Privacy Policy — AlyCE Log Analyzer

_Last updated: 1 January 2027_

AlyCE Log Analyzer is a personal project by Gianpaolo (gianpaoloi), its publisher and data controller for this policy. It is not a TeamSystem product and is not affiliated with or endorsed by TeamSystem; it can analyze AlyCE-format logs produced by other software. It is a desktop application for reading, filtering and tailing
structured application logs. It is not a hosted service: there is no AlyCE
account, no AlyCE server, and the application does not collect telemetry,
analytics or advertising identifiers.

## Data that stays on your computer

Log files, ZIP archives and live log events you open are processed locally on
your computer. Loaded log entries are held in memory for analysis and are not
uploaded anywhere by the application, except for the specific text you
explicitly choose to send to an AI provider (see
[Network connections](#network-connections-the-application-can-make)).

To work between runs, the application stores the following locally, in its own
application data (including a local SQLite database and browser-profile
storage for the web build):

- your preferences and configuration, including anonymization/redaction rules
  and custom user-name lists used by the anonymizer;
- saved Explorer views (search text, filter selections, grouping and sort you
  choose to save) and Explorer/Live grouping preferences;
- favourite folders and recently used file paths;
- Grafana import presets and the last import link you used;
- AI provider configuration and prompt templates you save, AI answer history
  and usage totals (see below);
- custom interface languages and skins you create;
- the application's own diagnostic log files, kept for a configurable number
  of days (14 by default).

**AI answer history.** When you use AI assistance, the application keeps a
local history of answers and usage totals (provider, model, timestamps, token
counts reported by the provider and durations) so the AI page can show usage
statistics. At most the last 5,000 answers and 365 days are kept; older
entries are removed when a new answer is recorded, and monthly CSV archives
of the history may be written locally. This history stays on your computer.

Configuration export/import is initiated by you; the exported file contains
the configuration above, so treat it as you would any file that may contain
search terms, paths or names from your environment. The import preview lists
saved views by name and count only, never by what they search for.

## Credentials

If you choose to remember a Grafana Cloud sign-in (service-account token or
session cookie) or an AI provider API key, the secret is protected before it
is stored:

- on Windows, with DPAPI for your Windows account;
- on macOS, in the macOS Keychain;
- on Linux, in the Secret Service (for example GNOME Keyring or KWallet)
  through libsecret, when available.

When no operating-system keyring is available, the application falls back to
its previous local protection and marks the value with a `dp1:` prefix; the
sign-in dialog warns when this weaker fallback is in use, so it is never
silent. The Grafana session cookie is an exception to where secrets live: it
is encrypted and kept in the browser profile's local storage rather than in
the application database, because a session needs a new cookie each time
anyway.

"Forget sign-in" removes the stored Grafana credential. Credentials are sent
only to the service they belong to: the Grafana instance you import from, or
the AI provider you configured.

## Network connections the application can make

- **Grafana Cloud import** — connects to the Grafana/Loki instance in the link
  you paste, using the sign-in you provide, to download the log lines you
  requested. Grafana (or whoever operates that instance) processes the
  request under its own privacy policy.
- **AI assistance (off by default)** — only text you explicitly send goes to
  the AI provider you configured. Sending is available from several pages
  (Explorer, Overview, Triage, Live and log detail), always on an explicit
  action by you. Log text passes through the built-in redactor before
  sending, and a preview is shown according to your settings; redaction is
  best-effort, not a guarantee, so review what you send. The provider
  processes what it receives under its own privacy policy and retention
  rules.
- **Update check** — if enabled, the built-in updater asks GitHub at startup
  whether a newer release of AlyCE Log Analyzer exists and, if you accept the
  update, downloads the installer from the project's GitHub Releases and
  verifies its published SHA-256 hash. The check can be disabled in the
  settings. As with any network request, GitHub sees your IP address and
  standard request metadata; GitHub's own privacy policy applies.
- **Feedback** — the feedback form prepares a GitHub issue containing the
  application version, operating system, installation mode and the details
  and log excerpts you choose to include. Nothing is sent until you review
  and confirm the issue on GitHub; from that point the issue is public and
  GitHub's retention and privacy policy apply. Do not include secrets or
  personal data you do not want published.
- **Network Live Watch** — listens for log events pushed to it over UDP. It
  binds the loopback address only by default; accepting events from other
  machines requires explicitly enabling all interfaces. Events received this
  way are processed locally like any other log.

The questions you type in the Log analysis page are kept in the app database on your computer, as *recent
questions*, up to 50 of them; clear them with the *Clear history* button. Only the text you typed is kept. They
are sent to the AI provider only when you press Ask AI.

Exports you create (CSV, log format, and the log analysis report as HTML, TXT, Markdown or PDF) are written where
you choose. The HTML report is self-contained and makes no external requests. Printing goes through your own
print dialog. Redaction in every report is best-effort, so review the file before sharing it.

## Your control and removing your data

You can delete saved views, favourites, presets, AI history and remembered
sign-ins inside the application. Uninstalling the application does **not**
remove its local database and application data; to remove everything, delete
the application's data folder after uninstalling and use "Forget sign-in"
beforehand so remembered credentials are removed from the operating-system
credential store as well. Because no data is collected by the developer on
any server, there is nothing held elsewhere to request, correct or erase;
data you sent to Grafana, an AI provider or GitHub is governed by those
services' policies and controls.

## Contact

Publisher / data controller: **Gianpaolo (gianpaoloi)**, maintainer of this
personal project.

Questions about this policy can be raised as an issue at
<https://github.com/gianpaoloi/AlyCE_LogAnalyzer/issues>. GitHub issues are
public, so do not put sensitive personal data, credentials or log contents in
an issue.

## Changes

If a future version changes what data is stored or transmitted, this policy
will be updated in the project repository before or with that release, and the
date above will change.
