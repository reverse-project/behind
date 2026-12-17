#!/usr/bin/env bash

set -Eeuo pipefail
trap 'publish_error "$LINENO"' ERR
source "$(dirname "${BASH_SOURCE[0]}")/container-publish-common.sh"

if (( $# > 1 )); then
    printf '[publish] ERROR: usage: %s [repository-prefix]\n' "$0" >&2
    exit 1
fi

repository=$(publish_repository "${1:-}")
cd "$(dirname "${BASH_SOURCE[0]}")"
scripts=(publish-*-container.sh)
publish_login "$repository"
publish_log "Publishing ${#scripts[@]} images to $repository"
for index in "${!scripts[@]}"; do
    publish_log "[$((index + 1))/${#scripts[@]}] Running ${scripts[index]}"
    bash "${scripts[index]}" "$repository" --skip-login
done
publish_log "Published all ${#scripts[@]} images"