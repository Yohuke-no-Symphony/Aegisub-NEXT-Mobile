#!/bin/bash
set -euo pipefail

export LC_ALL=C.UTF-8 LANGUAGE=en

source "$(dirname -- "${BASH_SOURCE[0]}")/core-source.sh"
resolve_mobile_core
destination=${1:?A cache directory for the shared core source is required.}
mkdir -p -- "$destination"
destination=$(cd -- "$destination" && pwd -P)
signature=$( { printf '%s\n' "$source_commit"; shasum -a 256 "$build_patch" "$koumori_patch" "$preview_patch" "$workspace_state_patch" "$preview_source" "$mobile_distribution/prepare-core.sh" "$mobile_distribution/core-source.sh"; } | shasum -a 256 | awk '{print $1}')
if [[ -f "$destination/source/.mobile-source" && $(cat "$destination/source/.mobile-source") == "$signature" ]]; then
    exit 0
fi

python3 - "$destination" "$signature" "$mobile_distribution" <<'PY'
import fcntl
from pathlib import Path
import subprocess
import sys
import tempfile

root, signature, distribution = Path(sys.argv[1]), sys.argv[2], sys.argv[3]
source = root / "source"
with (root / ".prepare.lock").open("a+") as lock:
    fcntl.flock(lock, fcntl.LOCK_EX)
    marker = source / ".mobile-source"
    if marker.is_file() and marker.read_text().strip() == signature:
        sys.exit(0)
    with tempfile.TemporaryDirectory(dir=root, prefix=".prepare-") as temporary:
        staged = Path(temporary) / "source"
        subprocess.run(["bash", "-euo", "pipefail", "-c",
                        'source "$1/core-source.sh"; resolve_mobile_core; prepare_mobile_core_source "$2"',
                        "prepare-mobile-core", distribution, str(staged)], check=True)
        (staged / ".mobile-source").write_text(signature + "\n")
        previous = Path(temporary) / "previous"
        if source.exists():
            source.rename(previous)
        try:
            staged.rename(source)
        except OSError:
            if previous.exists():
                previous.rename(source)
            raise
PY
