#!/usr/bin/env bash
# Run only on a disposable Linux CI runner with Docker.
set -Eeuo pipefail
out=$(realpath "${1:?release directory required}")
image=$(docker build -q - <<'DOCKER'
FROM debian:13
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends systemd systemd-sysv python3 ca-certificates && rm -rf /var/lib/apt/lists/*
ENV container=docker
STOPSIGNAL SIGRTMIN+3
CMD ["/sbin/init"]
DOCKER
)
start_guest() {
  ct=$(docker run -d --privileged --cgroupns=private --tmpfs /run --tmpfs /tmp \
    -v "$out:/assets:ro" -v "$PWD/deploy/proxmox/tests:/tests:ro" "$image")
  for _ in {1..60}; do
    if docker exec "$ct" systemctl list-jobs >/dev/null 2>&1; then return; fi
    sleep 1
  done
  return 1
}
ct=""
cleanup() {
  local status=$?
  [[ -n "$ct" ]] || return
  if (( status )); then docker logs --tail 40 "$ct" || true; docker exec "$ct" journalctl -u mealplanner -u mealplanner-codex -n 40 --no-pager || true; fi
  docker rm -f "$ct" >/dev/null
}
trap cleanup EXIT
start_guest
curl -fsSL --retry 4 https://github.com/shareonline/MealPlanner/releases/download/v1.5.0/mealplanner-linux-x64.tar.gz |
  docker exec -i "$ct" sh -c 'cat > /tmp/mealplanner-v1.5.0.tar.gz'
docker exec "$ct" python3 /tests/guest.py --upgrade-from-v150
docker rm -f "$ct" >/dev/null
start_guest
docker exec "$ct" python3 /tests/guest.py
docker restart "$ct" >/dev/null
for _ in {1..60}; do
  if docker exec "$ct" systemctl is-active --quiet mealplanner; then
    if docker exec "$ct" python3 /tests/guest.py --check; then exit 0; fi
  fi
  sleep 1
done
exit 1
