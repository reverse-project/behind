#!/usr/bin/env bash
set -Eeuo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/container-refresh-common.sh"
trap 'container_error "$?" "$LINENO"' ERR
refresh_deployment "core-tools" "web-database-migrator" "web" "core-tools" "web-database-migrator" "web" "$@"
