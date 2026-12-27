#!/usr/bin/env bash
set -euo pipefail

MODE="compiled"
TAG="latest"
REPO="akkurse/z-city-sbox"

while [[ $# -gt 0 ]]; do
  case "$1" in
    --mode)
      MODE="${2:-}"
      shift 2
      ;;
    --tag)
      TAG="${2:-}"
      shift 2
      ;;
    --repo)
      REPO="${2:-}"
      shift 2
      ;;
    -h|--help)
      echo "Usage: $0 [--mode compiled|source] [--tag latest|v1.0.0] [--repo owner/name]"
      exit 0
      ;;
    *)
      echo "[ERROR] Unknown argument: $1" >&2
      exit 1
      ;;
  esac
done

case "${MODE}" in
  compiled) ASSET_NAME="zcity_pack-compiled.zip" ;;
  source)   ASSET_NAME="zcity_pack-source.zip" ;;
  *)
    echo "[ERROR] --mode must be 'compiled' or 'source' (got '${MODE}')." >&2
    exit 1
    ;;
esac

if ! command -v curl >/dev/null 2>&1; then
  echo "[ERROR] curl is required." >&2
  exit 1
fi
if ! command -v unzip >/dev/null 2>&1; then
  echo "[ERROR] unzip is required." >&2
  exit 1
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
TARGET_DIR="${REPO_ROOT}/Assets/zcity_pack"

if [[ "${TAG}" == "latest" ]]; then
  URL="https://github.com/${REPO}/releases/latest/download/${ASSET_NAME}"
else
  URL="https://github.com/${REPO}/releases/download/${TAG}/${ASSET_NAME}"
fi

TMP_ZIP="$(mktemp -t "zcity_${ASSET_NAME}.XXXXXX.zip")"
trap 'rm -f "${TMP_ZIP}"' EXIT

echo "[Z-City] Downloading ${ASSET_NAME} (${MODE}) from:"
echo "  ${URL}"
curl -L --fail --retry 3 -o "${TMP_ZIP}" "${URL}"

mkdir -p "${TARGET_DIR}"
echo "[Z-City] Extracting into ${TARGET_DIR} ..."
unzip -qo "${TMP_ZIP}" -d "${TARGET_DIR}"

echo "[Z-City] Done! Assets/zcity_pack (${MODE}) is ready."
