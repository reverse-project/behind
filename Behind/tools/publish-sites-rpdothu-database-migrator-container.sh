#!/usr/bin/env bash
set -Eeuo pipefail
trap 'publish_error "$LINENO"' ERR
source "$(dirname "${BASH_SOURCE[0]}")/container-publish-common.sh"
publish_container "Sites/Behind.Sites.RPDotHu.Database.Migrator" "sites/rpdothu-database-migrator" "$@" || exit $?
