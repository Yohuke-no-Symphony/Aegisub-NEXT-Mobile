#!/bin/bash

mobile_root=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd -P)
mobile_distribution="$mobile_root/Shared/Distribution"
build_patch="$mobile_distribution/AegiNext.Mobile.Build.patch"
koumori_patch="$mobile_distribution/AegiNext.Koumori.Aot.patch"
preview_patch="$mobile_distribution/AegiNext.Preview.patch"
workspace_state_patch="$mobile_distribution/AegiNext.WorkspaceState.patch"
preview_source="$mobile_distribution/Renderer/ProjectSceneRenderer.MobilePreview.cs"

resolve_mobile_core() {
    local override=${1:-}
    source_repository=${override:-"$mobile_root/Shared/Vendor/AegiNext"}
    source_repository=$(cd -- "$source_repository" && pwd -P) || return 1
    if [[ -n $override ]]; then
        source_commit=$(git -C "$source_repository" rev-parse --verify HEAD) || return 1
        source_status=clean
        if [[ -n $(git -C "$source_repository" status --porcelain --untracked-files=normal) ]]; then
            source_status=modified
        fi
    else
        source_commit=$(git -C "$mobile_root" ls-files --stage -- Shared/Vendor/AegiNext |
            awk '$1 == "160000" && $3 == "0" { print $2 }')
        if [[ -z $source_commit ]] || ! git -C "$source_repository" cat-file -e "$source_commit^{commit}"; then
            printf '%s\n' 'Could not read the pinned shared core commit. Initialize the Shared/Vendor/AegiNext submodule first.' >&2
            return 1
        fi
        source_status=clean
    fi
}

prepare_mobile_core_source() {
    local source_root=$1 source_override=${2:-} shared_renderer=${3:-true} project
    mkdir -p -- "$source_root"
    if [[ -z $source_override ]]; then
        git -C "$source_repository" archive "$source_commit" -- \
            Directory.Build.props Directory.Build.targets Directory.Packages.props NuGet.Config scripts/build \
            src/AegiNext.Core src/AegiNext.Application src/AegiNext.SubtitleFormats src/AegiNext.Rendering src/AegiNext.Koumori src/AegiNext.Inference src/AegiNext.Speech |
            tar -xf - -C "$source_root"
    else
        mkdir -p -- "$source_root/src" "$source_root/scripts"
        cp -- "$source_repository"/{Directory.Build.props,Directory.Build.targets,Directory.Packages.props,NuGet.Config} "$source_root/"
        cp -R -- "$source_repository/scripts/build" "$source_root/scripts/"
        for project in Core Application SubtitleFormats Rendering Koumori Inference Speech; do
            rsync -a --exclude bin --exclude obj "$source_repository/src/AegiNext.$project" "$source_root/src/"
        done
    fi

    local ceiling
    ceiling=$(dirname -- "$source_root")
    # Android restores neutral and RID-specific references into one NuGet assets file.
    GIT_CEILING_DIRECTORIES="$ceiling" git -C "$source_root" apply "$build_patch"
    GIT_CEILING_DIRECTORIES="$ceiling" git -C "$source_root" apply "$koumori_patch"
    if [[ ! -f "$source_root/src/AegiNext.Application/Workspace/ProjectWorkspaceStateStore.cs" ]]; then
        GIT_CEILING_DIRECTORIES="$ceiling" git -C "$source_root" apply "$workspace_state_patch"
    fi
    if [[ $shared_renderer == true ]]; then
        GIT_CEILING_DIRECTORIES="$ceiling" git -C "$source_root" apply "$preview_patch"
        cp -- "$preview_source" "$source_root/src/AegiNext.Rendering/Projects/"
    fi
}
