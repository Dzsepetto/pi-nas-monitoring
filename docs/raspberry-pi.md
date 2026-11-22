# Raspberry Pi Setup

The Pi NAS Admin backend runs exclusively on a **Raspberry Pi** and requires access to Linux system commands, mounted storage devices, and Hard Disk Sentinel.

This document describes the Raspberry Pi requirements and configuration needed to run the project.

---

## System Requirements

- Raspberry Pi with a 64-bit Linux operating system
- Network connection (LAN or Tailscale)
- Connected and mounted HDDs
- ASP.NET Core 8 application deployment
- Hard Disk Sentinel for Linux
- Required Linux utilities and permissions

The backend can be published as a self-contained .NET application, so installing the .NET runtime on the Raspberry Pi is not required.

---

## Required Packages

Install the required system utilities:

```bash
sudo apt update
sudo apt install util-linux hdparm smartmontools hd-idle
```

| Package | Purpose |
|---|---|
| util-linux | Storage detection using `lsblk` |
| hdparm | HDD power state monitoring |
| smartmontools | SMART diagnostics utilities |
| hd-idle | Automatic HDD standby |

Hard Disk Sentinel for Linux must be installed separately.

---

## Storage Configuration

The application identifies storage devices using filesystem UUIDs instead of `/dev/sda` or `/dev/sdb`, because device names can change after reboot.

Find connected drives:

```bash
lsblk -f
```

Find UUIDs:

```bash
sudo blkid
```

Create a mount directory for each drive:

```bash
sudo mkdir -p /mnt/<your-drive-name>
```

Configure persistent mounts in `/etc/fstab` using the correct UUIDs, filesystem types, and mount points.

Example:

```text
UUID=<your-drive-uuid> /mnt/<your-drive-name> <filesystem-type> defaults,nofail 0 2
```

Verify the mount:

```bash
findmnt /mnt/<your-drive-name>
```

Repeat these steps for each additional drive.

The UUIDs and configured mount points must match the entries used by the API in `Data/storageConfig.json`.

---

## HDD Power Management

The project uses `hd-idle` to automatically put inactive HDDs into standby.

The intended inactivity timeout is **15 minutes**.

Enable the service:

```bash
sudo systemctl enable --now hd-idle
```

Check its status:

```bash
systemctl status hd-idle
```

The actual idle timeout and monitored devices must be configured in the installed version of `hd-idle`.

Check HDD power state:

```bash
sudo hdparm -C /dev/sda
```

**Important:** HDD standby detection depends on the USB-to-SATA adapter. Some adapters may not support `hdparm` correctly.

---

## Hard Disk Sentinel

Hard Disk Sentinel for Linux is required to monitor HDD health, temperature, power-on hours, and SMART information.

The ARM64 version must be installed on the Raspberry Pi and made executable.

For detailed installation instructions, see:

**[Installing Hard Disk Sentinel on Raspberry Pi](./hdsentinel.md)**

The API uses Hard Disk Sentinel to collect disk diagnostics. Scans may wake sleeping HDDs, so the frontend requires user confirmation before starting a scan.

The API service account must also have permission to execute the HDSentinel binary.

---

## Linux Permissions

The API requires permission to execute system monitoring commands.

Most storage information is collected using:

```bash
lsblk
df
```

HDD power state monitoring uses:

```bash
sudo -n /usr/sbin/hdparm -C /dev/sdX
```

The API service account must be permitted to execute the required privileged commands without an interactive password prompt.

Configure these permissions using:

```bash
sudo visudo -f /etc/sudoers.d/pi-admin-api
```

Grant access only to the exact commands and arguments required by the application, including the configured HDSentinel executable.

Do not grant unrestricted root access or unrestricted passwordless sudo.

Verify permissions using the same Linux account that runs the API.

---

## Backend Deployment

Publish the backend for Raspberry Pi ARM64:

```bash
dotnet publish -c Release -r linux-arm64 --self-contained true -p:PublishSingleFile=true -o ./publish
```

Copy the published application and required configuration files to the Raspberry Pi.

The API should run as a dedicated `systemd` service.

Example service configuration:

```ini
[Unit]
Description=Pi NAS Admin API
After=network.target

[Service]
WorkingDirectory=/opt/pi-admin-api
ExecStart=/opt/pi-admin-api/pi-admin-api
Restart=always
RestartSec=5
User=pi-admin
Environment=ASPNETCORE_ENVIRONMENT=Production

[Install]
WantedBy=multi-user.target
```

The executable path and service account must match the actual deployment.

Enable the service:

```bash
sudo systemctl daemon-reload
sudo systemctl enable --now pi-admin-api
```

Check the API logs:

```bash
sudo journalctl -u pi-admin-api -f
```

---

## Network Access

The backend must be reachable by the React frontend.

Both the deployed website and the locally running Vite development server connect to the **live Raspberry Pi API**.

Requirements:

- The Raspberry Pi API service must be running.
- The configured API port must be reachable.
- HTTPS should be used for remote access.
- CORS must allow the configured frontend origins.
- Tailscale can provide private remote connectivity.

The API should not be exposed directly to the public internet without appropriate security controls.

---

## Verification

After setup, verify the required components:

```bash
lsblk -f
findmnt /mnt/hdd
findmnt /mnt/hdd1
systemctl status hd-idle
systemctl status pi-admin-api
```

Verify that the API service account can execute the required monitoring commands.

Finally, test the authenticated storage and system endpoints through the React frontend or Swagger.

---

## Important Notes

- The backend runs only on the Raspberry Pi.
- Storage monitoring should avoid waking standby HDDs.
- HDSentinel scans are initiated explicitly.
- Disk usage and diagnostics values are cached in memory.
- API configuration and JWT secrets must remain outside source control.