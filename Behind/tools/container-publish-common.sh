#!/usr/bin/env bash
source "$(dirname "${BASH_SOURCE[0]}")/container-common.sh"

publish_log() { container_log "$@"; }
publish_error() { container_error "$?" "$1"; }
publish_repository() { container_repository "$@"; }
publish_login() { container_login "$@"; }

publish_cleanup_manifest() {
    if [[ ${PUBLISH_MANIFEST_CREATED:-false} == true ]]; then
        publish_log "Cleaning up manifest $PUBLISH_MANIFEST"
        if ! podman manifest rm "$PUBLISH_MANIFEST"; then
            printf '[publish] ERROR: could not remove manifest %s\n' "$PUBLISH_MANIFEST" >&2
        fi
    fi
}

publish_container() {
    local project=$1 image=$2
    shift 2
    if (( $# > 2 )) || [[ ${2:-} != "" && ${2:-} != "--skip-login" ]]; then
        printf '[publish] ERROR: usage: %s [repository-prefix] [--skip-login]\n' "$0" >&2
        return 1
    fi

    local repository version project_dir
    if ! repository=$(publish_repository "${1:-}"); then
        return 1
    fi
    project_dir="$(cd "$(dirname "${BASH_SOURCE[0]}")/../src/$project" && pwd)" || publish_error "$LINENO"
    PUBLISH_MANIFEST="behind-${image//\//-}-manifest"
    PUBLISH_MANIFEST_CREATED=false
    trap publish_cleanup_manifest EXIT

    if [[ ${2:-} != "--skip-login" ]]; then
        publish_login "$repository" || publish_error "$LINENO"
    fi

    publish_log "Publishing $image to $repository"
    publish_log "[1/8] Reading project version"
    version=$(dotnet msbuild "$project_dir/$(basename "$project").csproj" -getProperty:Version) || publish_error "$LINENO"
    if [[ -z "$version" ]]; then
        printf '[publish] ERROR: project version is empty\n' >&2
        return 1
    fi

    cd "$project_dir" || publish_error "$LINENO"
    publish_log "[2/8] Building linux-x64 image"
    dotnet publish /t:PublishContainer -r linux-x64 -c Release -p:SelfContained=true -p:LocalRegistry=Podman -p:ContainerRepository=reverse-project/behind/$image -p:ContainerImageTags=x64 || publish_error "$LINENO"
    publish_log "[3/8] Building linux-arm64 image"
    dotnet publish /t:PublishContainer -r linux-arm64 -c Release -p:SelfContained=true -p:LocalRegistry=Podman -p:ContainerRepository=reverse-project/behind/$image -p:ContainerImageTags=arm64 || publish_error "$LINENO"
    publish_log "[4/8] Creating manifest"
    podman manifest create "$PUBLISH_MANIFEST" || publish_error "$LINENO"
    PUBLISH_MANIFEST_CREATED=true
    publish_log "[5/8] Adding architecture images"
    podman manifest add "$PUBLISH_MANIFEST" "reverse-project/behind/$image:x64" || publish_error "$LINENO"
    podman manifest add "$PUBLISH_MANIFEST" "reverse-project/behind/$image:arm64" || publish_error "$LINENO"
    publish_log "[6/8] Pushing latest"
    podman manifest push "$PUBLISH_MANIFEST" "docker://$repository/$image:latest" || publish_error "$LINENO"
    publish_log "[7/8] Pushing version $version"
    podman manifest push "$PUBLISH_MANIFEST" "docker://$repository/$image:$version" || publish_error "$LINENO"
    publish_log "[8/8] Removing local manifest"
    podman manifest rm "$PUBLISH_MANIFEST" || publish_error "$LINENO"
    PUBLISH_MANIFEST_CREATED=false
    publish_log "Published $repository/$image (latest, $version)"
}
