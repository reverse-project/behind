#!/usr/bin/env bash
set -Eeuo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/container-refresh-common.sh"
trap 'container_error "$?" "$LINENO"' ERR

if (( $# > 2 )); then
    printf '[refresh] ERROR: usage: %s [registry] [repository-prefix]\n' "$0" >&2
    exit 1
fi
refresh_arguments "$@"
container_login "$REFRESH_REPOSITORY"
script_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
scripts=(refresh-web.sh refresh-site-fse.sh refresh-site-rpdothu.sh refresh-site-behinddothu.sh)
container_log "Refreshing ${#scripts[@]} deployments"
for index in "${!scripts[@]}"; do
    container_log "[$((index + 1))/${#scripts[@]}] Running ${scripts[index]}"
    bash "$script_dir/${scripts[index]}" "$REFRESH_REGISTRY" "$REFRESH_REPOSITORY" --skip-login
done
container_log "Refreshed all ${#scripts[@]} deployments"
