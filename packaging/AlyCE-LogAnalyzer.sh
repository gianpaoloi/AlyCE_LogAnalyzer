#!/usr/bin/env bash
# AlyCE Log Analyzer — Linux/macOS launcher for the self-hosted web build.
#
# Starts the server on a free loopback port, opens the system browser on it and
# stops the server when this script ends (Ctrl+C or closing the terminal).
# The server only ever binds to 127.0.0.1: it has no authentication, by design.
# A fresh random access token per launch keeps other local users/processes out;
# the browser exchanges it for a cookie on first navigation.
#
# Optional: ALYCE_PORT=5050 ./AlyCE-LogAnalyzer.sh  to prefer a specific port.
set -u

cd "$(dirname "$0")" || exit 1

if [ ! -x ./LogAnalyzer ]; then
    # Archives built on another OS can lose the executable bit.
    chmod +x ./LogAnalyzer 2>/dev/null || true
fi
if [ ! -x ./LogAnalyzer ]; then
    echo "LogAnalyzer executable not found next to this script." >&2
    echo "Extract the whole archive and run the launcher from the extracted folder." >&2
    exit 1
fi

port_in_use() {
    # True if something already accepts TCP connections on 127.0.0.1:$1.
    (exec 3<>"/dev/tcp/127.0.0.1/$1") 2>/dev/null && { exec 3>&- 3<&-; return 0; }
    return 1
}

open_browser() {
    if command -v xdg-open >/dev/null 2>&1; then
        xdg-open "$1" >/dev/null 2>&1 &
    elif command -v open >/dev/null 2>&1; then
        open "$1" >/dev/null 2>&1 &
    else
        echo "Open this address in your browser: $1"
    fi
}

start_port="${ALYCE_PORT:-5000}"
server_pid=""

# 256-bit per-launch token. Respect one the user exported; otherwise generate.
if [ -z "${ALYCE_ACCESS_TOKEN:-}" ]; then
    ALYCE_ACCESS_TOKEN="$(head -c 32 /dev/urandom | od -An -tx1 | tr -d ' \n')"
    export ALYCE_ACCESS_TOKEN
fi

cleanup() {
    if [ -n "$server_pid" ] && kill -0 "$server_pid" 2>/dev/null; then
        kill "$server_pid" 2>/dev/null
        wait "$server_pid" 2>/dev/null
    fi
}
trap cleanup EXIT INT TERM

# Prefer 5000 (the documented default), then walk up until a port binds.
for offset in $(seq 0 49); do
    port=$((start_port + offset))
    if port_in_use "$port"; then
        continue
    fi

    url="http://127.0.0.1:$port"
    open_url="$url/?alyce_token=$ALYCE_ACCESS_TOKEN"
    LogAnalyzer__BindUrl="$url" ./LogAnalyzer &
    server_pid=$!

    # Wait until the server answers, or dies (port taken in the meantime, etc.).
    for _ in $(seq 1 100); do
        if ! kill -0 "$server_pid" 2>/dev/null; then
            break
        fi
        if port_in_use "$port"; then
            echo "AlyCE Log Analyzer is running at $url"
            echo "Press Ctrl+C to stop it."
            open_browser "$open_url"
            wait "$server_pid"
            exit $?
        fi
        sleep 0.2
    done

    # This port did not come up; make sure no half-started server is left behind.
    cleanup
    server_pid=""
done

echo "Could not start AlyCE Log Analyzer: no free loopback port found near $start_port." >&2
exit 1
