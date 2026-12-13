#!/usr/bin/env bash
CONTAINER_ACTION=refresh
source "$(dirname "${BASH_SOURCE[0]}")/container-common.sh"

refresh_arguments() {
    if (( $# > 3 )) || [[ ${3:-} != "" && ${3:-} != "--skip-login" ]]; then
        printf '[refresh] ERROR: usage: %s [registry] [repository-prefix]\n' "$0" >&2
        return 1
    fi
    REFRESH_REGISTRY=${1:-ghcr.io}
    if [[ "$REFRESH_REGISTRY" == */* ]]; then
        printf '[refresh] ERROR: registry must be a hostname and optional port, without a URL scheme or path\n' >&2
        return 1
    fi
    REFRESH_REPOSITORY=$(container_repository "${2:-$REFRESH_REGISTRY/reverse-project/behind}")
    if [[ "$REFRESH_REPOSITORY" != "$REFRESH_REGISTRY/"* ]]; then
        printf '[refresh] ERROR: repository registry must match %s\n' "$REFRESH_REGISTRY" >&2
        return 1
    fi
    export BEHIND_REPOSITORY="$REFRESH_REPOSITORY"
    REFRESH_SKIP_LOGIN=${3:-}
}

refresh_deployment() {
    local tools_image=$1 migrator_image=$2 app_image=$3
    local tools_service=$4 migrator_service=$5 app_service=$6
    shift 6
    refresh_arguments "$@"

    if [[ "$REFRESH_SKIP_LOGIN" != "--skip-login" ]]; then
        container_login "$REFRESH_REPOSITORY"
    fi

    local -a services=("$tools_service" "$migrator_service" "$app_service")
    local -a images=("$tools_image" "$migrator_image" "$app_image")
    local actual expected index
    container_log "Refreshing $app_service from $REFRESH_REPOSITORY"
    container_log "[1/7] Checking Compose service images"
    for index in "${!services[@]}"; do
        expected="$REFRESH_REPOSITORY/${images[index]}:latest"
        actual=$(podman compose --profile init config --images "${services[index]}")
        if [[ "$actual" != "$expected" ]]; then
            printf '[refresh] ERROR: Compose service %s resolves to %s, expected %s\n' "${services[index]}" "$actual" "$expected" >&2
            return 1
        fi
    done
    for index in "${!images[@]}"; do
        container_log "[$((index + 2))/7] Pulling ${images[index]}:latest"
        podman pull "$REFRESH_REPOSITORY/${images[index]}:latest"
    done
    container_log "[5/7] Generating missing configuration with $tools_service"
    podman compose --profile init run --rm "$tools_service"
    container_log "[6/7] Running $migrator_service"
    podman compose --profile init run --rm "$migrator_service"
    container_log "[7/7] Recreating $app_service"
    podman compose up -d --force-recreate --no-deps "$app_service"
    container_log "Refreshed $app_service"
}
