#!/usr/bin/env bash
set -Eeuo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/container-refresh-common.sh"
trap 'container_error "$?" "$LINENO"' ERR
refresh_deployment "sites/rpdothu-tools" "sites/rpdothu-database-migrator" "sites/rpdothu" "site-rpdothu-tools" "site-rpdothu-database-migrator" "site-rpdothu" "$@"
