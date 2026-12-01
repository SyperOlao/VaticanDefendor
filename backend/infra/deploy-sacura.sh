#!/usr/bin/env bash
set -euo pipefail
umask 077

# Installed on Sacura as the forced command for the GitHub Actions SSH key.
revision=${SSH_ORIGINAL_COMMAND:-${1:-}}
if [[ ! $revision =~ ^[0-9a-f]{40}$ ]]; then
    echo "Expected a Git commit SHA." >&2
    exit 2
fi

root=/opt/vatican-defendor
env_file=/etc/vatican-defendor/backend.env
repo=(git --git-dir="$root/git")
exec 9>"$root/deploy.lock"
flock -w 1200 9

"${repo[@]}" fetch origin main:refs/remotes/origin/main
main=$("${repo[@]}" rev-parse refs/remotes/origin/main)
if ! "${repo[@]}" merge-base --is-ancestor "$revision" "$main"; then
    echo "Commit $revision does not belong to origin/main." >&2
    exit 2
fi
if [[ -L $root/current ]]; then
    active=$(basename "$(readlink "$root/current")")
    if [[ $revision != "$active" ]] && "${repo[@]}" merge-base --is-ancestor "$revision" "$active"; then
        echo "Skipping $revision because production is already at $active."
        exit 0
    fi
fi

release=$root/releases/$revision
if [[ ! -d $release ]]; then
    staging=$(mktemp -d "$root/releases/.pending.XXXXXX")
    trap 'rm -rf -- "$staging"' EXIT
    "${repo[@]}" archive "$revision" backend | tar -xf - -C "$staging"
    mv -T "$staging" "$release"
    trap - EXIT
fi

cd "$release/backend/infra"
compose=(docker compose --env-file "$env_file" --project-name vatican-prod --parallel 2
    -f compose.yaml -f compose.sacura.yaml)
"${compose[@]}" config --quiet
"${compose[@]}" pull --ignore-buildable
"${compose[@]}" build
"${compose[@]}" up -d --no-build --remove-orphans --wait --wait-timeout 600

python3 - "$env_file" <<'PY'
import json
import subprocess
import sys

import stack

def compose(*args, capture=False):
    return subprocess.run(
        ["docker", "compose", "--env-file", sys.argv[1], "--project-name", "vatican-prod",
         "-f", "compose.yaml", "-f", "compose.sacura.yaml", *args],
        check=True, text=True, stdout=subprocess.PIPE if capture else None,
    ).stdout

config = json.loads(compose("config", "--format", "json", capture=True))
stack.verify(config, require_initializers=True, compose_runner=compose)
PY

url=https://sacura-test.duckdns.org
curl --fail --silent --show-error --retry 5 --max-time 10 "$url/health/ready"
printf '\n'
curl --fail --silent --show-error --retry 5 --max-time 10 \
    --output /dev/null "$url/media/vatican-shop-media/avatars/knight-v1.png"
curl --fail --silent --show-error --retry 5 --max-time 10 \
    --output /dev/null "$url/analytics/health"
analytics_start=$(curl --fail --silent --show-error --max-time 10 --output /dev/null \
    --write-out '%{redirect_url}' "$url/analytics/")
if [[ $analytics_start != "$url/analytics/superset/dashboard/vatican-runs/" ]]; then
    echo "The Superset entry must redirect to the runs dashboard." >&2
    exit 1
fi
ln -sfnT "$release" "$root/current"
echo "Deployed $revision to $url"
