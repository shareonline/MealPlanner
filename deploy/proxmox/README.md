# MealPlanner on Proxmox VE

Run the following in a **Proxmox VE node's root shell** on an x86-64 system with Debian 13 template support. This helper is maintained by the MealPlanner project. It uses Proxmox's own container, storage and template tools.

```bash
curl -fL --retry 3 https://raw.githubusercontent.com/shareonline/MealPlanner/main/deploy/proxmox/create-lxc.sh -o /root/create-mealplanner-lxc.sh && bash /root/create-mealplanner-lxc.sh
```

**Simple** creates an unprivileged Debian 13 container with 2 cores, 2 GiB RAM, 12 GiB disk, DHCP on `vmbr0`, and automatic startup on host boot. PostgreSQL and the .NET 11 API run as systemd services in that container. PostgreSQL uses local peer authentication for the dedicated `mealplanner` service account. The installer generates separate random read and admin keys.

**Advanced** lets you choose the container ID, hostname, resources, template and disk storage, network bridge, optional VLAN, DHCP or a static IPv4 address, and local or external PostgreSQL. The node needs space for a Debian template and a container disk. The guest needs outbound HTTPS for GitHub releases and access to Debian package mirrors.

### Use an existing PostgreSQL LXC

Create a dedicated database owned by a login role on your existing PostgreSQL server. For example, from a PostgreSQL administrator's `psql` session:

```sql
CREATE ROLE mealplanner LOGIN;
\password mealplanner
CREATE DATABASE mealplanner OWNER mealplanner;
```

Allow connections from the API container's address in the server's firewall, `listen_addresses` and `pg_hba.conf`. In **Advanced → external**, enter the server hostname, port, database, role and password. Verified TLS is the default. For a private CA, provide the path to a PEM CA bundle readable by the service user inside the API container. For a trusted private network with a server configured for plain PostgreSQL, explicitly choose `disable`. The setup tests the credentials and starts the API with EF Core migrations enabled.

### Connect Home Assistant

Enter the new container with `pct enter <CTID>` on the node. In its root shell:

```bash
mealplanner pair
```

This displays the API URL and the key for viewing meals. Run `mealplanner key show admin` to get the key for generating weeks and saving preferences. Install [MealPlanner in Marketplace or HACS](https://my.home-assistant.io/redirect/hacs_repository/?owner=shareonline&repository=MealPlanner&category=integration), restart Home Assistant, then enter the URL and the appropriate key under **Settings → Devices & services → Add integration → MealPlanner**. The API listens on the container's LAN IPv4 addresses. Use an HTTPS reverse proxy when clients reach it over an untrusted network.

### Manage the installation

**Codex i containeren.** Kør `mealplanner update` og derefter `mealplanner` som root i containeren. Vælg **9) Opsæt Codex-agent i containeren**, eller kør `mealplanner codex setup` direkte. Godkend Codex-enhedskoden i browseren. Indsæt en eksisterende agentnøgle fra Home Assistant, eller tryk Enter for at oprette eller genbruge en nøgle. Åbn **AI-forbindelse → Serverens opsætning → Test den gemte forbindelse** i Home Assistant.

Guiden installerer Codex fra npm og kører agenten under brugeren `mealplanner-codex`. Login gemmes i `/var/lib/mealplanner-codex`, og agentnøglen gemmes i `/etc/mealplanner-codex/agent.key`. Efter genstart forbinder tjenesten automatisk. Kør `journalctl -u mealplanner-codex -n 30 --no-pager` for at se loggen. Ved udløbet login eller tilbagekaldt nøgle kan du køre guiden igen.

Run `mealplanner` as root inside the container for the menu. The same operations are available as commands.

Hvis en ældre installation viser `mealplanner: command not found`, så kør denne ene gang i containeren. Derefter kan du skrive `mealplanner` direkte i samme terminal.

```sh
PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin /usr/local/sbin/mealplanner update
```

| Command | Result |
| --- | --- |
| `mealplanner update --reboot` | Installs the latest stable GitHub release, verifies its SHA-256 digest, restarts the API, checks an authenticated database-backed request, then reboots the guest. The current version exits without rebooting. |
| `mealplanner update` | Performs the same upgrade and health check, keeping the guest running. |
| `mealplanner ai openai` / `anthropic` / `off` | Configures the text model and provider key interactively, or disables provider-based text generation. |
| `mealplanner auto-update on` | Checks for updates at 04:00, 10:00, 16:00 and 22:00 in the guest's time zone, with a random delay of up to 15 minutes. A successful upgrade reboots the guest. If a check was missed, the timer catches up after startup. |
| `mealplanner auto-update off` / `status` | Disables the timer or shows its status. Scheduled updates are off by default. |
| `mealplanner database external` / `local` | Selects the database, restarts the API, and verifies the new connection. A failed health check restores the previous settings. |
| `mealplanner key show admin` / `read` | Displays the selected key in the root terminal. |
| `mealplanner key rotate admin` / `read` | Generates a replacement, restarts and verifies the API, then displays the new key. Rotating the admin key preserves Home Assistant access. After rotating the read key, enter it in Home Assistant's reauthentication flow. |

Configuration and keys live in `/etc/mealplanner/appsettings.Production.json` and survive upgrades. Each local database upgrade saves a PostgreSQL custom-format dump to `/var/backups/mealplanner/before-update.dump`. Include the CT in your normal Proxmox backups. For an external database, schedule backups on its PostgreSQL server.

The Home Assistant AI setup stores its provider configuration in PostgreSQL. The API encrypts its provider key with ASP.NET Core Data Protection. Include the service user's key ring under `/var/lib/mealplanner/.aspnet/DataProtection-Keys` in backups when moving to another container, or re-enter the provider key in MealPlanner after restoring.

Switching databases selects an existing data set or initializes an empty one. To move existing plans, restore a PostgreSQL dump into the destination before switching. A failed application upgrade attempts to reactivate the previous binaries. Restoring database changes from a backup is a separate operator action.

### Recovery and diagnostics

```bash
systemctl status mealplanner
journalctl -u mealplanner -n 100 --no-pager
systemctl list-timers mealplanner-update.timer
journalctl -u mealplanner-update.service
```

If initial provisioning stops after container creation, keep that CT. Start it if stopped, use `pct enter <CTID>`, and resume **inside the container**:

```bash
apt-get update && apt-get install -y ca-certificates curl python3
curl -fL --retry 3 https://github.com/shareonline/MealPlanner/releases/latest/download/mealplanner-admin.py -o /root/mealplanner-admin.py &&
  python3 /root/mealplanner-admin.py install local
```

Use `install external` for an external database. A retry reuses any saved configuration and keys. Subsequent database changes use `mealplanner database`.
