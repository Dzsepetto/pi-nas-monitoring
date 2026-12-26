#!/usr/bin/python3 -I
"""Root-owned helper for the two configured photo NAS hard drives."""
import datetime
import fcntl
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import sys
import tempfile

CONFIG = Path("/etc/default/hd-idle")
DISKS = {
    "1EA63C65A63C4017": "/dev/disk/by-id/ata-WDC_WD50NPZZ-00A9JT0_WD-WX12D42FPF6R",
    "3E6A68956A684C29": "/dev/disk/by-id/ata-WDC_WD50NPZZ-00A9JT0_WD-WX72DA0E7908",
}
TIMEOUTS = {0, 300, 600, 900, 1800, 3600, 7200}
ENV = {"PATH": "/usr/sbin:/usr/bin:/sbin:/bin", "LC_ALL": "C"}
LOCK_DIR = Path("/run/pi-storage-power")


def run(*args, timeout=15):
    result = subprocess.run(args, capture_output=True, text=True, timeout=timeout, env=ENV)
    if result.returncode:
        raise RuntimeError(f"{Path(args[0]).name} failed: {result.stderr.strip() or result.stdout.strip()}")
    return result.stdout.strip()


def resolve_drive(uuid):
    disk_id = Path(DISKS[uuid])
    disk = disk_id.resolve(strict=True)
    if not re.fullmatch(r"/dev/sd[a-z]+", str(disk)) or not stat.S_ISBLK(disk.stat().st_mode):
        raise RuntimeError("Configured device is not a supported HDD.")

    info = run("/usr/bin/lsblk", "-dn", "-o", "TYPE,ROTA", str(disk)).split()
    if info != ["disk", "1"]:
        raise RuntimeError("Configured device is not a rotational disk.")

    # Ensure the current filesystem UUID still belongs to this physical disk.
    partition = Path("/dev/disk/by-uuid", uuid).resolve(strict=True)
    if not stat.S_ISBLK(partition.stat().st_mode):
        raise RuntimeError("Configured UUID does not refer to a block device.")
    parent = run("/usr/bin/lsblk", "-dn", "-o", "PKNAME", str(partition))
    if parent != disk.name:
        raise RuntimeError("Filesystem UUID does not match the authorized HDD.")
    return disk_id


def read_config():
    metadata = CONFIG.lstat()
    if not stat.S_ISREG(metadata.st_mode) or metadata.st_uid != 0 or metadata.st_mode & 0o022:
        raise RuntimeError("hd-idle configuration must be a root-owned regular file.")
    return CONFIG.read_text(encoding="utf-8"), stat.S_IMODE(metadata.st_mode)


def parse_config(text):
    lines = text.splitlines(keepends=True)
    indexes = [i for i, line in enumerate(lines) if re.match(r"^\s*HD_IDLE_OPTS\s*=", line)]
    if len(indexes) != 1:
        raise RuntimeError("Expected exactly one HD_IDLE_OPTS entry.")

    i = indexes[0]
    match = re.fullmatch(r'\s*HD_IDLE_OPTS\s*=\s*"([^"]*)"\s*', lines[i])
    if not match:
        raise RuntimeError("Unsupported HD_IDLE_OPTS format.")

    # Fail closed on unknown options; do not silently discard administrator settings.
    tokens = match.group(1).split()
    if len(tokens) != 2 + 4 * len(DISKS) or tokens[:2] != ["-i", "0"]:
        raise RuntimeError("Unsupported options. Migrate to the documented by-id configuration first.")
    ids = {path: uuid for uuid, path in DISKS.items()}
    policy = {}
    for offset in range(2, len(tokens), 4):
        flag, path, idle_flag, seconds = tokens[offset:offset + 4]
        if flag != "-a" or idle_flag != "-i" or path not in ids or not seconds.isascii() or not seconds.isdigit():
            raise RuntimeError("Only the two authorized by-id paths are supported.")
        uuid = ids[path]
        value = int(seconds)
        if uuid in policy or value not in TIMEOUTS:
            raise RuntimeError("Duplicate HDD or unsupported idle timeout.")
        policy[uuid] = value
    if set(policy) != set(DISKS):
        raise RuntimeError("Missing authorized HDD policy.")
    return lines, i, policy


def render_config(lines, index, policy):
    options = ["-i", "0"]
    for uuid, path in DISKS.items():
        options.extend(["-a", path, "-i", str(policy[uuid])])
    changed = list(lines)
    changed[index] = 'HD_IDLE_OPTS="' + " ".join(options) + '"\n'
    return "".join(changed)


def write_config(text, mode):
    # Write a temporary root-owned file on the same filesystem and replace atomically.
    fd, filename = tempfile.mkstemp(prefix=".hd-idle.", dir=CONFIG.parent)
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as file:
            os.fchmod(file.fileno(), mode)
            file.write(text)
            file.flush()
            os.fsync(file.fileno())
        os.replace(filename, CONFIG)
        directory = os.open(CONFIG.parent, os.O_DIRECTORY)
        try:
            os.fsync(directory)
        finally:
            os.close(directory)
    finally:
        if os.path.exists(filename):
            os.unlink(filename)


def restart():
    run("/usr/bin/systemctl", "restart", "hd-idle.service", timeout=30)
    run("/usr/bin/systemctl", "is-active", "--quiet", "hd-idle.service")


def service_running():
    result = subprocess.run(
        ["/usr/bin/systemctl", "is-active", "--quiet", "hd-idle.service"],
        capture_output=True, timeout=10, env=ENV
    )
    return result.returncode == 0


def snapshot(uuid, disk, policy):
    power_state = "unknown"
    error = None
    try:
        output = run("/usr/sbin/hdparm", "-C", str(disk), timeout=5)
        match = re.search(r"^\s*drive state is:\s*(.*?)\s*$", output, re.MULTILINE | re.IGNORECASE)
        if match:
            power_state = {
                "active/idle": "active", "standby": "standby",
                "sleeping": "sleep", "sleep": "sleep"
            }.get(match.group(1).lower(), "unknown")
    except (RuntimeError, OSError, subprocess.SubprocessError) as exc:
        error = str(exc)
    return {
        "uuid": uuid,
        "isSupported": True,
        "powerState": power_state,
        "idleTimeoutSeconds": policy[uuid],
        "automaticStandbyEnabled": policy[uuid] > 0,
        "powerStateCheckedAt": datetime.datetime.now(datetime.timezone.utc).isoformat(),
        "serviceRunning": service_running(),
        "powerStateError": error,
    }


def main():
    if os.geteuid() != 0:
        raise RuntimeError("This helper must run as root.")
    if len(sys.argv) not in (3, 4):
        raise RuntimeError("Usage: pi-storage-power get UUID | set UUID SECONDS")
    command, uuid = sys.argv[1:3]
    uuid = uuid.upper()
    if uuid not in DISKS or command not in ("get", "set"):
        raise RuntimeError("Unknown command or unauthorized HDD.")
    if command == "get" and len(sys.argv) != 3:
        raise RuntimeError("Unexpected argument.")
    if command == "set":
        if len(sys.argv) != 4 or sys.argv[3] not in {str(n) for n in TIMEOUTS}:
            raise RuntimeError("Unsupported idle timeout.")
        seconds = int(sys.argv[3])

    LOCK_DIR.mkdir(mode=0o700, exist_ok=True)
    info = LOCK_DIR.lstat()
    if not stat.S_ISDIR(info.st_mode) or info.st_uid != 0 or stat.S_IMODE(info.st_mode) != 0o700:
        raise RuntimeError("Unsafe lock directory.")
    fd = os.open(LOCK_DIR / "lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    with os.fdopen(fd, "w") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        disk = resolve_drive(uuid)
        original, mode = read_config()
        lines, index, policy = parse_config(original)
        if command == "set" and policy[uuid] != seconds:
            policy[uuid] = seconds
            if read_config()[0] != original:
                raise RuntimeError("Configuration changed concurrently. Retry the request.")
            try:
                write_config(render_config(lines, index, policy), mode)
                restart()
            except Exception:
                # Best-effort restore the previous policy if application fails.
                try:
                    write_config(original, mode)
                    restart()
                except Exception as rollback_error:
                    raise RuntimeError(f"Failed to apply policy and restore previous configuration: {rollback_error}")
                raise
        print(json.dumps(snapshot(uuid, disk, policy), ensure_ascii=False))


if __name__ == "__main__":
    try:
        main()
    except Exception as exc:
        print(str(exc), file=sys.stderr)
        sys.exit(1)
