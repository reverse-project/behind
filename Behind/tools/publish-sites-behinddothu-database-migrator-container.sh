#!/usr/bin/env bash
set -Eeuo pipefail
trap 'publish_error "$LINENO"' ERR
source "$(dirname "${BASH_SOURCE[0]}")/container-publish-common.sh"
publish_container "Sites/Behind.Sites.BehindDotHu.Database.Migrator" "sites/behinddothu-database-migrator" "$@" || exit $?
