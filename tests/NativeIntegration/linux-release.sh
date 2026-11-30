#!/bin/sh
# Invoked via SSH with the gzip-compressed standalone build on stdin.
set -eu
work=$(mktemp -d /tmp/notamorph-acceptance.XXXXXXXX)
name=notamorph-pulse-${work##*.}
cleanup() {
    docker stop -t 1 "$name" >/dev/null 2>&1 || true
    rm -rf -- "$work"
}
trap cleanup EXIT
trap 'exit 1' HUP INT TERM
cd "$work"
tar -xzf -
mkdir socket
chmod 777 socket  # PulseAudio in the container runs under its own uid. Parent is private.
docker run --rm -d --name "$name" -v "$work/socket:/sink" debian:bookworm-slim sh -ec '
    apt-get update -qq
    DEBIAN_FRONTEND=noninteractive apt-get install -qq --no-install-recommends pulseaudio pulseaudio-utils >/tmp/install.log
    exec pulseaudio --system --daemonize=no --exit-idle-time=-1 -n \
        -L "module-null-sink sink_name=notamorph rate=48000 channels=2" \
        -L "module-native-protocol-unix socket=/sink/pulse auth-anonymous=1"
' >/dev/null
for i in $(seq 1 180); do
    test ! -S socket/pulse || break
    sleep 1
done
test -S socket/pulse
PULSE_SERVER="unix:$work/socket/pulse" PULSE_SINK=notamorph timeout 70 ./NativeSmoke.x86_64 -batchmode -nographics -logFile player.log >/dev/null &
player=$!
observed=0
for i in $(seq 1 80); do
    inputs=$(docker exec -e PULSE_SERVER=unix:/sink/pulse "$name" pactl list short sink-inputs)
    if printf '%s\n' "$inputs" | grep -E '2ch 48000Hz'; then observed=1; break; fi
    kill -0 "$player" 2>/dev/null || break
    sleep .125
done
status=0
wait "$player" || status=$?
cat player.log
test "$status" = 0 && test "$observed" = 1 && grep -q NOTAMORPH_NATIVE_OK player.log && ! grep -qi 'FMOD initialized on nosound' player.log
