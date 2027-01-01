#!/usr/bin/env bash
#
# fetch-models.sh — put the models this daemon is for into place.
#
#   ./deploy/fetch-models.sh          # fetch what is missing, verify what is there
#
# Two to hear with (whisper, and Peel Listen 1, the one Speech:Recogniser=peel chooses), one to speak with
# (mesm-tts Heart) and one to tell whether a turn is finished (Smart Turn, fp32), 593MB together. They live
# in the unit's StateDirectory rather than the install prefix, because deploy.sh syncs that prefix with
# `rsync --delete` and these must survive a deploy.
#
# This script is the single declaration of what those files are — their URLs and their digests. It
# is called by deploy/setup.sh on a development host, and installed as
# /usr/bin/tks-voice-fetch-models on a packaged one; packaging/models/PKGBUILD greps the RECOGNITION_,
# SYNTHESIS_, TURN_ and PEEL_ assignments below and hands them to makepkg as its source array. Every
# path to a model therefore reads the same URLs against the same digests, and there is no second copy
# to drift.
#
# Those lines are parsed as text. Keep them one plain `NAME=value` per line at the start of a line — a
# continuation, an export or an `if` around one leaves the PKGBUILD's source array empty, which fails
# its build rather than packaging something else.
#
# Knobs:
#   TKS_SPEECH_MODELS=0    do nothing and say so — this host will neither hear nor speak
#   TKS_SPEECH_KOKORO=1    fetch Kokoro as well (325MB), for a host with Speech:Synthesiser=kokoro
#   MODEL_DIR              where they go (default /var/lib/tks-voice/models)
#   MODEL_OWNER            the account to give the directory to when run as root (default kgsm)
#
set -euo pipefail

MODEL_DIR="${MODEL_DIR:-/var/lib/tks-voice/models}"
MODEL_OWNER="${MODEL_OWNER:-kgsm}"

RECOGNITION_MODEL_NAME="ggml-small.en.bin"
RECOGNITION_MODEL_URL="https://huggingface.co/ggerganov/whisper.cpp/resolve/main/${RECOGNITION_MODEL_NAME}"
RECOGNITION_MODEL_SHA256="c6138d6d58ecc8322097e0f987c32f1be8bb0a18532a3f88f734d1bbf9c41e5d"

# mesm-tts Heart v2g, Apache-2.0, at a fixed revision: Kokoro's af_heart voice, distilled.
SYNTHESIS_MODEL_NAME="mesm-heart-v2g.onnx"
SYNTHESIS_MODEL_URL="https://huggingface.co/mesmertech/mesm-tts/resolve/40a3b2aa25ac9f1eea64b7ecb1da39891590820e/onnx/heart/v2g.onnx"
SYNTHESIS_MODEL_SHA256="3194a5d447e4f34333f1764d3da4ffab546acee728d57539c887c5b6b4e8eb1a"

# Peel Listen 1, Apache-2.0, at a fixed revision: the 71mb build's four files under its size's folder and the two it
# shares at the top, into PEEL_MODEL_DIR. The two lists are in the same order, one digest to a file.
PEEL_MODEL_DIR="peel-listen-1"
PEEL_MODEL_URL="https://huggingface.co/BananaPeelLabs/peel-listen-1/resolve/e0b0d515b74bdc63f7ca8dd63a95493038d35392"
PEEL_MODEL_FILES="71mb/encoder.int8.onnx 71mb/decoder.int8.onnx 71mb/joiner.int8.onnx 71mb/tokens.txt bpe.vocab low-memory.cfg"
PEEL_MODEL_SHA256S="1d4aebf88769c32a29b0c57a27b66cb6e857b2816a42543f44715a92bb903299 f563130651337cc46c051b1610feca10c546efe0831d4a9e4add25b896543baa 7aa80a0f34fc9892ced0786ca352e479462386dba265788535a198fa718b2cb7 a238b7a0fa67aa6be998ca13dd129d69c50639970583e32232dd149e5448210a 61b1d1041920f2c48a351a62775aa03170a90dc1ba1ccbc5da600a8ea94863b1 bb0501c263af84372a9f859cea1e24ce53ed53961c05002de341c54c8b2520bd"

# Kokoro is not packaged and is fetched only when asked for, so its lines are not among the parsed ones.
KOKORO_NAME="kokoro.onnx"
KOKORO_URL="https://github.com/Lyrcaxis/KokoroSharpBinaries/releases/download/v2.0.0/${KOKORO_NAME}"
KOKORO_SHA256="0cfd5e79aab70a3d8c1a57dc639835110ddb32c9f5ff4fdd1f4db202ea43bb05"

# Smart Turn v3.2 from the official pipecat-ai/smart-turn-v3 repository at a fixed revision, BSD-2-Clause
# (stated on the model card). The file's name says gpu and it is the fp32 build, which is the one this
# daemon runs on the processor: the int8 build gives different verdicts on different runtimes.
TURN_MODEL_NAME="smart-turn-v3.2-gpu.onnx"
TURN_MODEL_URL="https://huggingface.co/pipecat-ai/smart-turn-v3/resolve/f766f81d3cfdf7737ac64aad813d91bbfd56bf93/${TURN_MODEL_NAME}"
TURN_MODEL_SHA256="ab8dc64b88713f90b571c15b714bd1330e6c883cad8763dacf65c9376dc539be"

# Standalone rather than sourced from deploy-common.sh: a packaged node has no deploy/ directory.
log()  { printf '\033[1;34m>> %s\033[0m\n' "$*"; }
warn() { printf '\033[1;33m** %s\033[0m\n' "$*" >&2; }

sha256_matches() {   # $1 = file, $2 = expected digest
    [[ "$(sha256sum "$1" | cut -d' ' -f1)" == "$2" ]]
}

# One model: present and correct is a no-op, present and wrong is replaced, absent is fetched.
# $1 = what it is for, $2 = filename, $3 = url, $4 = digest, $5 = human size
fetch_model() {
    local what="$1" name="$2" url="$3" digest="$4" size="$5"
    local model="${MODEL_DIR}/${name}"

    if [[ -f "$model" ]] && sha256_matches "$model" "$digest"; then
        return 0
    fi

    # A file that is present and wrong is worse than one that is absent: it loads, behaves badly, and
    # reads as a tuning problem. So it goes BEFORE the fetch is attempted rather than after it
    # succeeds — if the download then fails, this host reports having no model, which is true and
    # actionable, instead of quietly producing nonsense.
    if [[ -f "$model" ]]; then
        warn "${model} does not match its expected digest — discarding it and re-fetching"
        rm -f "$model"
    fi

    log "fetching the ${what} model (~${size}, once) → ${model}"
    install -d -m 0755 "$(dirname "$model")"

    # Downloaded beside the target and moved into place only once verified, so an interrupted fetch
    # leaves no half-file to load.
    local tmp="${model}.partial"
    if ! curl -fL --retry 3 --retry-delay 2 -o "$tmp" "$url"; then
        rm -f "$tmp"
        warn "could not fetch the ${what} model — the daemon will start without it."
        warn "  try again:  ${0}"
        return 0
    fi

    if ! sha256_matches "$tmp" "$digest"; then
        rm -f "$tmp"
        warn "the downloaded ${what} model does not match its expected digest — discarded."
        return 0
    fi

    mv -f "$tmp" "$model"
    log "${what} model installed ✓"
}

[[ "${TKS_SPEECH_MODELS:-1}" == "0" ]] && {
    log "skipping the models (TKS_SPEECH_MODELS=0) — this host will neither hear nor speak"
    exit 0
}

# systemd's StateDirectory= creates this before the daemon starts, so on a running host it is
# already here and owned correctly. Creating it covers the case where nothing has started yet —
# a package installed but never activated.
if [[ ! -d "$MODEL_DIR" ]]; then
    install -d -m 0755 "$MODEL_DIR"
    [[ "$(id -u)" -eq 0 ]] && chown "${MODEL_OWNER}:${MODEL_OWNER}" "$MODEL_DIR"
fi

fetch_model "hearing"  "$RECOGNITION_MODEL_NAME" "$RECOGNITION_MODEL_URL" "$RECOGNITION_MODEL_SHA256" "488MB"
fetch_model "speaking" "$SYNTHESIS_MODEL_NAME"   "$SYNTHESIS_MODEL_URL"   "$SYNTHESIS_MODEL_SHA256"   "2.3MB"
fetch_model "end-of-turn" "$TURN_MODEL_NAME"     "$TURN_MODEL_URL"        "$TURN_MODEL_SHA256"        "32MB"
read -r -a _peel_files <<< "$PEEL_MODEL_FILES"
read -r -a _peel_digests <<< "$PEEL_MODEL_SHA256S"
for _i in "${!_peel_files[@]}"; do
    fetch_model "Peel Listen 1" "${PEEL_MODEL_DIR}/${_peel_files[$_i]}" "${PEEL_MODEL_URL}/${_peel_files[$_i]}" \
        "${_peel_digests[$_i]}" "71MB in all"
done
[[ "${TKS_SPEECH_KOKORO:-0}" == "1" ]] && fetch_model "Kokoro" "$KOKORO_NAME" "$KOKORO_URL" "$KOKORO_SHA256" "325MB"

# Root fetching on behalf of the service account leaves files it owns; the daemon reads them as
# MODEL_OWNER and would find them unreadable if the mode were tighter than this.
if [[ "$(id -u)" -eq 0 ]]; then
    chown "${MODEL_OWNER}:${MODEL_OWNER}" "${MODEL_DIR}/${RECOGNITION_MODEL_NAME}" \
        "${MODEL_DIR}/${SYNTHESIS_MODEL_NAME}" "${MODEL_DIR}/${TURN_MODEL_NAME}" \
        "${MODEL_DIR}/${KOKORO_NAME}" 2> /dev/null || true
    chown -R "${MODEL_OWNER}:${MODEL_OWNER}" "${MODEL_DIR}/${PEEL_MODEL_DIR}" 2> /dev/null || true
fi
