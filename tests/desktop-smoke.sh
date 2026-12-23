#!/usr/bin/env bash
# Linux, under Xvfb. Close the renderer abruptly to verify independent host lifetime.
set -euo pipefail
data=$(mktemp -d)
export Dispatch__DataDirectory="$data"
export Dispatch__Port=5378
"$1" --desktop >"$data/host.log" 2>&1 &
host=$!
trap 'kill "$host" 2>/dev/null || true; wait "$host" || true; rm -rf "$data"' EXIT
for _ in {1..60}; do
  window=$(xwininfo -root -tree | awk '/"Dispatch".*1250x820/ {print $1;exit}')
  [[ -n "$window" ]] && break
  sleep 1
done
[[ -n "$window" ]] || { sed -E 's/(pair=)[[:xdigit:]]+/\1[redacted]/g' "$data/host.log"; exit 1; }
sleep 4
xkill -id "$window"
sleep 3
curl --fail --silent http://127.0.0.1:5378/health
grep -E 'VmRSS|RssAnon' /proc/$host/status
start=$(awk '{print $14+$15}' /proc/$host/stat)
sleep 5
end=$(awk '{print $14+$15}' /proc/$host/stat)
echo "Idle host CPU ticks over five seconds: $((end-start)) at $(getconf CLK_TCK) Hz"
echo 'PASS native window, independent worker host and renderer exit'
