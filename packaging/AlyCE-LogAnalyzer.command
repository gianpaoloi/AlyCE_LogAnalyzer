#!/usr/bin/env bash
# macOS double-click launcher: Finder runs .command files in Terminal.
# All the work is in the .sh next to it, so Linux and macOS share one script.
exec "$(dirname "$0")/AlyCE-LogAnalyzer.sh" "$@"
