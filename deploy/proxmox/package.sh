#!/usr/bin/env bash
# Build the self-contained Linux release from the repository root.
set -Eeuo pipefail
out=${1:?Usage: package.sh OUTPUT_DIRECTORY}
mkdir -p "$out"
out=$(realpath "$out")
work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
dotnet publish MealPlanner.WebApi/MealPlanner.WebApi.csproj -c Release -r linux-x64 --self-contained true -o "$work/api"
install -m 755 deploy/proxmox/mealplanner-admin.py "$work/mealplanner-admin.py"
install -d "$work/agents"
install -m 644 agents/{worker,mealplanner_client}.py "$work/agents/"
install -m 644 deploy/proxmox/mealplanner*.service deploy/proxmox/mealplanner*.timer deploy/proxmox/mealplanner-cli.conf LICENSE "$work/"
tar -C "$work" -czf "$out/mealplanner-linux-x64.tar.gz" .
install -m 755 "$work/mealplanner-admin.py" "$out/mealplanner-admin.py"
