#!/usr/bin/env bash
set -Eeuo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/container-refresh-common.sh"
trap 'container_error "$?" "$LINENO"' ERR
refresh_deployment "sites/fse-tools" "sites/fse-database-migrator" "sites/fse" "site-fse-tools" "site-fse-database-migrator" "site-fse" "$@"
