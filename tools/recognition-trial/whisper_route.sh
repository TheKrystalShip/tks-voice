#!/usr/bin/env bash
# Transcribes each WAV through the live whisper route, primed as it is in use. Prints name<TAB>text.
# usage: whisper_route.sh <wav>...
set -euo pipefail
header=$(tks-login header panel)
for w in "$@"; do
    text=$(curl -s --max-time 60 -H "$header" -H 'Content-Type: audio/wav' --data-binary @"$w" \
        https://assistant.thekrystalship.com/speech/transcribe |
        python3 -I -c 'import sys, json; print(json.load(sys.stdin).get("text", ""))')
    printf '%s\t%s\n' "$(basename "$w" .wav)" "$text"
done
