#!/usr/bin/env python3
"""Temporary XDG handler for returning an Epic authorization to Lunaria."""
import os
import re
import select
import signal
import socket
import subprocess
import sys
import tempfile
import time
from pathlib import Path

SCHEME = re.compile(r"eos\.[a-z0-9]{32}\Z")
MAX_URI = 8192


def valid_uri(scheme, uri):
    return bool(SCHEME.fullmatch(scheme) and uri.startswith(scheme + ":") and
                len(scheme) + 1 < len(uri) and len(uri.encode("utf-8")) < MAX_URI - 1 and
                not any(ord(c) <= 32 or ord(c) == 127 or c in '\"\\' for c in uri))


def remove_association(config, mime, desktop):
    """Remove only our exact entry, retaining unrelated MIME settings."""
    path = config / "mimeapps.list"
    if path.is_symlink():
        return
    try:
        original = path.read_text(encoding="utf-8")
        mode = path.stat().st_mode & 0o777
    except FileNotFoundError:
        return
    output = []
    for line in original.splitlines(keepends=True):
        key, sep, value = line.partition("=")
        if sep and key == mime:
            entries = value.rstrip("\r\n").split(";")
            if desktop in entries:
                remaining = [entry for entry in entries if entry and entry != desktop]
                if remaining:
                    output.append(key + "=" + ";".join(remaining) + ";\n")
                continue
        output.append(line)
    replacement = "".join(output)
    if replacement != original:
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=config, delete=False) as target:
            name = target.name
            os.fchmod(target.fileno(), mode)
            target.write(replacement)
        if path.read_text(encoding="utf-8") != original:
            os.unlink(name)
            return
        os.replace(name, path)


def server(scheme):
    if not SCHEME.fullmatch(scheme):
        return 1
    parent = os.getppid()
    runtime = Path(os.environ.get("XDG_RUNTIME_DIR", tempfile.gettempdir()))
    data = Path(os.environ.get("XDG_DATA_HOME", str(Path.home() / ".local/share")))
    config = Path(os.environ.get("XDG_CONFIG_HOME", str(Path.home() / ".config")))
    desktops = os.environ.get("XDG_CURRENT_DESKTOP", "").lower().split(":")
    if any(desktop in ("kde", "lxqt") for desktop in desktops) or (config / "mimeapps.list").is_symlink():
        return 1
    mime = "x-scheme-handler/" + scheme
    for existing in list(config.glob("*mimeapps.list")) + list((data / "applications").glob("*mimeapps.list")):
        try:
            lines = existing.read_text(encoding="utf-8").splitlines()
        except FileNotFoundError:
            continue
        if any(line.partition("=")[0].strip() == mime and line.partition("=")[2].strip() for line in lines):
            return 1
    query = subprocess.run(["xdg-mime", "query", "default", mime], capture_output=True, text=True, timeout=10)
    if query.returncode != 0 or query.stdout.strip():
        return 1
    apps = data / "applications"
    apps.mkdir(parents=True, exist_ok=True)
    config.mkdir(parents=True, exist_ok=True)
    desktop = "rlssdesk-epic-" + str(os.getpid()) + ".desktop"
    desktop_path = apps / desktop
    with tempfile.TemporaryDirectory(prefix="rlss-epic-", dir=runtime) as directory:
        path = str(Path(directory) / "return.sock")
        with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as listener:
            listener.bind(path)
            os.chmod(path, 0o600)
            listener.listen(1)
            # Desktop Exec arguments are quoted, not interpreted by a shell.
            def quote(value):
                return '"' + value.replace("%", "%%").replace("\\", "\\\\").replace('"', '\\"').replace("`", "\\`").replace("$", "\\$") + '"'
            command = " ".join(map(quote, [sys.executable, str(Path(__file__).resolve()), "callback", path])) + " %u"
            content = "[Desktop Entry]\nType=Application\nName=RLSSDesk Epic return\nNoDisplay=true\nExec=" + command + "\nMimeType=" + mime + ";\n"
            installed = False
            created = False
            uri = None
            try:
                signal.signal(signal.SIGTERM, lambda *_: sys.exit(0))
                with desktop_path.open("x", encoding="utf-8") as entry:
                    entry.write(content)
                created = True
                installed = True
                result = subprocess.run(["xdg-mime", "default", desktop, mime], capture_output=True, timeout=10)
                if result.returncode != 0:
                    return 1
                query = subprocess.run(["xdg-mime", "query", "default", mime], capture_output=True, text=True, timeout=10)
                if query.returncode != 0 or query.stdout.strip() != desktop:
                    return 1
                print("READY", flush=True)
                deadline = time.monotonic() + 600
                while True:
                    remaining = deadline - time.monotonic()
                    if remaining <= 0 or os.getppid() != parent:
                        return 1
                    ready, _, _ = select.select([listener], [], [], min(2, remaining))
                    if ready:
                        break
                connection, _ = listener.accept()
                with connection:
                    connection.settimeout(5)
                    payload = bytearray()
                    while len(payload) < MAX_URI:
                        chunk = connection.recv(MAX_URI - len(payload))
                        if not chunk:
                            break
                        payload.extend(chunk)
                    if len(payload) >= MAX_URI:
                        return 1
                    uri = payload.decode("utf-8", errors="strict")
                    if not valid_uri(scheme, uri):
                        return 1
            finally:
                if installed:
                    remove_association(config, mime, desktop)
                if created and desktop_path.exists() and desktop_path.read_text(encoding="utf-8") == content:
                    desktop_path.unlink()
            print(uri, flush=True)
            return 0


def callback(path, uri):
    with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as connection:
        connection.settimeout(5)
        connection.connect(path)
        connection.sendall(uri.encode("utf-8"))
    return 0


if __name__ == "__main__":
    try:
        if len(sys.argv) == 3 and sys.argv[1] == "server":
            sys.exit(server(sys.argv[2]))
        if len(sys.argv) == 4 and sys.argv[1] == "callback":
            sys.exit(callback(sys.argv[2], sys.argv[3]))
    except (OSError, ValueError, subprocess.SubprocessError):
        pass
    sys.exit(1)
