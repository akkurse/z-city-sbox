#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_PATH="${SCRIPT_DIR}/z_city.sbproj"

SERVER_NAME="${SERVER_NAME:-Z-City Server}"
MAX_PLAYERS="${MAX_PLAYERS:-32}"
START_MAP="${START_MAP:-3819060209}"
OWNERS="${OWNERS:-}"
AUTO_BOTS="${AUTO_BOTS:-6}"
PRIVACY="${PRIVACY:-public}"
BROADCAST_MSG="${BROADCAST_MSG:-}"
BROADCAST_INTERVAL="${BROADCAST_INTERVAL:-300}"

SBOX_DIR="${FACEPUNCH_ENGINE:-${SBOX_DIR:-$HOME/.local/share/Steam/steamapps/common/sbox}}"
if [[ -x "${SBOX_DIR}/sbox-server" ]]; then
  SBOX_SERVER="${SBOX_DIR}/sbox-server"
elif [[ -x "${SBOX_DIR}/sbox-server.exe" ]]; then
  SBOX_SERVER="${SBOX_DIR}/sbox-server.exe"
else
  echo "[ERROR] sbox-server not found under '${SBOX_DIR}'." >&2
  echo "Set FACEPUNCH_ENGINE or SBOX_DIR to your s&box Dedicated Server install directory." >&2
  exit 1
fi

echo "Launching Z-City Dedicated Server:"
echo "  Project : ${PROJECT_PATH}"
echo "  Name    : ${SERVER_NAME}"
echo "  Players : ${MAX_PLAYERS}"
echo "  Map     : ${START_MAP}"
echo "  Privacy : ${PRIVACY}"
echo "  Bots    : ${AUTO_BOTS}"
if [[ -n "${OWNERS}" ]]; then
  echo "  Owners  : ${OWNERS}"
fi
echo ""

exec "${SBOX_SERVER}" \
  +game "${PROJECT_PATH}" \
  +hostname "${SERVER_NAME}" \
  +maxplayers "${MAX_PLAYERS}" \
  +map "${START_MAP}" \
  +zcity_owners "${OWNERS}" \
  +zb_auto_bots "${AUTO_BOTS}" \
  +zcity_privacy "${PRIVACY}" \
  +zcity_broadcast_msg "${BROADCAST_MSG}" \
  +zcity_broadcast_interval "${BROADCAST_INTERVAL}" \
  "$@"
