#!/usr/bin/env bash
# Exercise the two interactive PVE paths without creating a real CT on the runner.
set -Eeuo pipefail
export MOCK_DIR
MOCK_DIR=$(mktemp -d)
trap 'rm -rf -- "$MOCK_DIR"' EXIT
cat > "$MOCK_DIR/command" <<'MOCK'
#!/usr/bin/env bash
set -eu
case ${0##*/} in
  pvesh) echo 120 ;;
  pveam)
    if [[ $1 == available ]]; then echo "system debian-13-standard_13.0-1_amd64.tar.zst"; fi ;;
  pvesm)
    echo 'Name Type Status'
    if [[ $3 == rootdir ]]; then echo 'local-lvm lvmthin active'; else echo 'local dir active'; fi ;;
  pct) echo "$*" >> "$MOCK_DIR/calls" ;;
  ip) exit 0 ;;
esac
MOCK
chmod +x "$MOCK_DIR/command"
for prog in pct pveam pvesh pvesm ip; do ln -s command "$MOCK_DIR/$prog"; done
export PATH="$MOCK_DIR:$PATH"
if printf '\004' | timeout 10s script -qefc 'bash deploy/proxmox/create-lxc.sh' /dev/null; then
  echo 'End-of-input unexpectedly selected an installation.' >&2
  exit 1
else
  [[ $? == 1 && ! -e "$MOCK_DIR/calls" ]]
fi
printf '\n' | script -qefc 'bash deploy/proxmox/create-lxc.sh' /dev/null
grep -Fq 'create 120 local:vztmpl/debian-13-standard_13.0-1_amd64.tar.zst --hostname mealplanner --unprivileged 1 --onboot 1' "$MOCK_DIR/calls"
grep -Fq 'python3 /root/mealplanner-admin.py install local' "$MOCK_DIR/calls"
printf '%s\n' 2 131 dinner 4 4096 24 local-lvm local vmbr1 42 192.0.2.10/24 192.0.2.1 external | script -qefc 'bash deploy/proxmox/create-lxc.sh' /dev/null
grep -Fq 'eth0,bridge=vmbr1,ip=192.0.2.10/24,gw=192.0.2.1,tag=42' "$MOCK_DIR/calls"
grep -Fq 'exec 131 -- python3 /root/mealplanner-admin.py install external' "$MOCK_DIR/calls"
