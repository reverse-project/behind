#!/usr/bin/env bash

container_log() {
    printf '[%s] %s\n' "${CONTAINER_ACTION:-publish}" "$*"
}

container_error() {
    printf '[%s] ERROR: command failed (exit %s) at line %s\n' "${CONTAINER_ACTION:-publish}" "$1" "$2" >&2
    exit "$1"
}

container_repository() {
    local repository=${1:-ghcr.io/reverse-project/behind}
    if [[ "$repository" != */* || "$repository" == */ || "$repository" == *://* || "$repository" == /* ]]; then
        printf '[%s] ERROR: expected a registry and repository prefix without a URL scheme or trailing slash: %s\n' "${CONTAINER_ACTION:-publish}" "$repository" >&2
        return 1
    fi
    printf '%s\n' "$repository"
}

container_login() {
    local registry=${1%%/*}
    container_log "Logging in to $registry"
    podman login "$registry"
}
