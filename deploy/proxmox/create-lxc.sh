#!/usr/bin/env bash
# Run from a Proxmox VE node shell. Installs the latest stable MealPlanner release.
set -Eeuo pipefail

fail() { printf 'MealPlanner: %s\n' "$*" >&2; exit 1; }
prompt() {
  local answer
  read -r -p "$1 [$2]: " answer || fail 'Installation cancelled.'
  printf '%s' "${answer:-$2}"
}
storage() {
  pvesm status --content "$1" | awk 'NR > 1 && $3 == "active" {print $1}'
}
choose_storage() {
  local available=$1 preferred=$2
  if grep -Fxq "$preferred" <<< "$available"; then printf '%s' "$preferred"; else head -n1 <<< "$available"; fi
}

[[ $EUID == 0 && $(uname -m) == x86_64 ]] || fail 'Use a root shell on an x86-64 Proxmox VE node.'
for command in pct pveam pvesm pvesh ip; do command -v "$command" >/dev/null || fail "Missing $command"; done
[[ -t 0 ]] || fail 'Run the downloaded script in an interactive node shell.'
echo '1) Simple: API and PostgreSQL in one unprivileged Debian 13 container'
echo '2) Advanced: configure container resources, networking and database location'
mode=$(prompt 'Installation' 1)
ctid=$(pvesh get /cluster/nextid)
rootstores=$(storage rootdir)
tplstores=$(storage vztmpl)
[[ -n $rootstores && -n $tplstores ]] || fail 'Enable storage for container root disks and container templates.'
diskstore=$(choose_storage "$rootstores" local-lvm)
tplstore=$(choose_storage "$tplstores" local)
name=mealplanner; cores=2; memory=2048; disk=12; bridge=vmbr0; address=dhcp; gateway=''; vlan=''; db=local
case $mode in
  1) ;;
  2)
    ctid=$(prompt 'Container ID' "$ctid")
    name=$(prompt 'Hostname' "$name")
    cores=$(prompt 'CPU cores' "$cores")
    memory=$(prompt 'RAM (MiB)' "$memory")
    disk=$(prompt 'Disk (GiB)' "$disk")
    diskstore=$(prompt "Disk storage ($(xargs <<< "$rootstores"))" "$diskstore")
    tplstore=$(prompt "Template storage ($(xargs <<< "$tplstores"))" "$tplstore")
    bridge=$(prompt 'Network bridge' "$bridge")
    vlan=$(prompt 'VLAN tag (blank for untagged)' '')
    address=$(prompt 'IPv4 CIDR or dhcp' "$address")
    if [[ $address != dhcp ]]; then gateway=$(prompt 'IPv4 gateway (blank for none)' ''); fi
    db=$(prompt 'PostgreSQL location: local or external' local)
    ;;
  *) fail 'Choose 1 or 2.' ;;
esac
[[ $ctid =~ ^[1-9][0-9]{2,8}$ && $cores =~ ^[1-9][0-9]*$ && $memory =~ ^[1-9][0-9]*$ && $disk =~ ^[1-9][0-9]*$ ]] || fail 'Invalid container ID or resource size.'
[[ $db == local || $db == external ]] || fail 'Choose local or external PostgreSQL.'
[[ $name =~ ^[a-zA-Z0-9][a-zA-Z0-9.-]*$ && $bridge =~ ^[a-zA-Z0-9_.-]+$ ]] || fail 'Invalid hostname or bridge.'
ip link show dev "$bridge" >/dev/null || fail "Bridge $bridge does not exist."
[[ -z $vlan || ( $vlan =~ ^[1-9][0-9]{0,3}$ && $vlan -le 4094 ) ]] || fail 'VLAN must be 1–4094.'
[[ $address == dhcp || $address =~ ^[0-9.]+/[0-9]{1,2}$ ]] || fail 'Enter an IPv4 CIDR or dhcp.'
[[ -z $gateway || $gateway =~ ^[0-9.]+$ ]] || fail 'Enter an IPv4 gateway.'
grep -Fxq "$diskstore" <<< "$rootstores" || fail 'Disk storage is unavailable.'
grep -Fxq "$tplstore" <<< "$tplstores" || fail 'Template storage is unavailable.'
net="name=eth0,bridge=$bridge,ip=$address${gateway:+,gw=$gateway}${vlan:+,tag=$vlan}"
pveam update
template=$(pveam available --section system | awk '$2 ~ /^debian-13-standard_.*_amd64.tar.(zst|xz|gz)$/ {print $2}' | sort -V | tail -n1)
[[ -n $template ]] || fail 'Debian 13 amd64 template is unavailable.'
volume="$tplstore:vztmpl/$template"
if ! pveam list "$tplstore" | awk '{print $1}' | grep -Fx "$volume" >/dev/null; then pveam download "$tplstore" "$template"; fi
echo "Creating CT $ctid ($name), $cores cores, $memory MiB, $disk GiB on $diskstore, $net, PostgreSQL: $db."
pct create "$ctid" "$volume" --hostname "$name" --unprivileged 1 --onboot 1 --cores "$cores" --memory "$memory" --swap 512 --rootfs "$diskstore:$disk" --net0 "$net"
echo "If provisioning is interrupted, enter CT $ctid with 'pct enter $ctid' and follow the resume instructions in deploy/proxmox/README.md."
pct start "$ctid"
pct exec "$ctid" -- bash -ec 'export DEBIAN_FRONTEND=noninteractive; apt-get -o Acquire::Retries=5 -o APT::Update::Error-Mode=any update && apt-get -y -o Acquire::Retries=5 install ca-certificates curl python3'
pct exec "$ctid" -- curl --fail --silent --show-error --location --retry 4 --proto '=https' --proto-redir '=https' https://github.com/shareonline/MealPlanner/releases/latest/download/mealplanner-admin.py -o /root/mealplanner-admin.py
pct exec "$ctid" -- python3 /root/mealplanner-admin.py install "$db"
echo "Manage the installation with 'pct enter $ctid', then 'mealplanner'."
