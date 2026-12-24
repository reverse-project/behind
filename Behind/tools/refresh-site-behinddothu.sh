#!/usr/bin/env bash
set -Eeuo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/container-refresh-common.sh"
trap 'container_error "$?" "$LINENO"' ERR
refresh_deployment "sites/behinddothu-tools" "sites/behinddothu-database-migrator" "sites/behinddothu" "site-behinddothu-tools" "site-behinddothu-database-migrator" "site-behinddothu" "$@"
