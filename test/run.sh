#!/bin/bash
# bash test/run.sh : tests updates against the real folder program and a bad server  (PORT=... when 18231 is taken)
[ -f "$TERMINUS_WOW" ] || { echo "TERMINUS_WOW must name a 3.3.5a Wow.exe, such as C:/Games/Terminus/Wow.exe"; exit 1; }
cd "$(dirname "$0")/.."; P=${PORT:-18231}; T="$(cygpath -m "$(mktemp -d)")"; mkdir -p "$T/store" "$T/bin" "$T/share"
pwsh -NoProfile -File build.ps1 -dist "$T/bin" -define ";TEST" -extra "$(cygpath -w "$PWD/test/Tests.cs")" | grep -E "error|warning"; [ -f "$T/bin/Terminus.exe" ] || exit 1
powershell -NoProfile -ExecutionPolicy Bypass -File ../server/updates/build.ps1 >/dev/null || exit 1; cp ../server/updates/dist/updates/{TerminusUpdates.exe,key.xml} "$T/bin/"
cat >"$T/part.sh" <<'X'
T=$1; P=$2; N=$3; D="$T/$N"; mkdir -p "$D/store" "$D/share"
node test/server.mjs "$D/store" $P & S=$!; "$T/bin/TerminusUpdates.exe" "$D/share" "http://127.0.0.1:$((P+1))/" >"$D/log" 2>&1 & U=$!; sleep 1; export TERMINUS_HOME="$(cygpath -w "$D/Games/Terminus")" TERMINUS_FEED="http://127.0.0.1:$P/feed.json"
timeout 240 "$T/bin/Terminus.exe" "$D" $P $((P+1)) "$(cygpath -m "$PWD")/launcher.json" $N >"$D/out" 2>&1; R=$?
kill $S $U; cat "$D/out"; [ $R = 0 ] || cat "$D/log"; exit $R
X
# four independent parts at the same time
bash "$T/part.sh" "$T" $P files & A=$!; bash "$T/part.sh" "$T" $((P+2)) copying & B=$!; bash "$T/part.sh" "$T" $((P+4)) bad & C=$!; bash "$T/part.sh" "$T" $((P+6)) window & W=$!
R=0; wait $A || R=1; wait $B || R=1; wait $C || R=1; wait $W || R=1; rm -rf "$T"; [ $R = 0 ] && echo "ALL PARTS PASSED"; exit $R
