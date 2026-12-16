#!/usr/bin/env bash
set -euo pipefail

cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."
data_dir="$HOME/inception-data"
if [[ $(id -u) == 0 ]]; then
  echo 'Deploy as a regular Linux user, not root.' >&2
  exit 1
fi
mkdir -p -- "$data_dir/client"
chmod 700 -- "$data_dir" "$data_dir/client"
# Preserve caller values through sudo without writing a dotenv file.
compose() {
  sudo -n env DATA_DIR="$data_dir" HOST_UID="$(id -u)" HOST_GID="$(id -g)" docker compose --env-file /dev/null "$@"
}
compose up -d --no-build --pull never --force-recreate
healthy=false
for attempt in $(seq 1 30); do
  if body=$(curl --noproxy '*' -fsS --max-time 3 http://127.0.0.1:8084/health) && \
     [[ "$body" == *'"service":"Inception.Client"'* && "$body" == *'"status":"Healthy"'* ]]; then
    printf '%s\n' "$body"
    healthy=true
    break
  fi
  sleep 2
done
if [[ "$healthy" != true ]]; then
  compose ps
  compose logs --tail=100
  exit 1
fi
# Verify the container's actual runtime UID can write into its bind mount.
compose exec -T app sh -ec \
  'f=$(mktemp /data/.deployment-check.XXXXXX); rm -- "$f"'

# Remove dangling images after successful health and storage checks.
sudo -n docker image prune -f
