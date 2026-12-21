"""Read only task status and timestamps for the running desktop profile."""
import ctypes
import json
from pathlib import Path
import sqlite3
import sys
from contextlib import closing


def query(path, sql, args=()):
    with closing(sqlite3.connect(path.as_uri() + "?mode=ro", uri=True, timeout=1)) as db:
        db.execute("PRAGMA trusted_schema=OFF")
        return db.execute(sql, args).fetchone() is not None


def running(pid):
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    kernel.OpenProcess.restype = ctypes.c_void_p
    handle = kernel.OpenProcess(0x100000, 0, pid)  # SYNCHRONIZE only
    if not handle:
        return ctypes.get_last_error() != 87  # unknown access is not proof of exit
    try:
        return kernel.WaitForSingleObject(ctypes.c_void_p(handle), 0) != 0
    finally:
        kernel.CloseHandle(ctypes.c_void_p(handle))


def active(home, started):
    # Old interrupted desktop sessions can leave stale inProgress rows.
    history = home / "thread_history_1.sqlite"
    if history.exists():
        if query(history, "SELECT 1 FROM thread_turns WHERE started_at>=? "
                 "AND completed_at IS NULL AND status='inProgress' LIMIT 1", (started - 1,)):
            return True
    elif query(home / "state_5.sqlite", "SELECT 1 FROM threads LIMIT 1"):
        raise ValueError("Unknown task history format")
    if query(home / "queue_1.sqlite", "SELECT 1 FROM queued_items LIMIT 1"):
        return True
    tasks = home / "process_manager/chat_processes.json"
    if tasks.exists():
        for item in json.loads(tasks.read_bytes()):
            pid = item.get("osPid")
            if pid and item["startedAtMs"] >= (started - 1) * 1000 and running(pid):
                return True
    return False


if __name__ == "__main__":
    try:
        base = Path.home()
        home = {"A": base / ".codex", "B": base / ".chatgpt-switcher/B/home"}[sys.argv[1]]
        sys.exit(11 if active(home, int(sys.argv[2])) else 0)
    except Exception:
        sys.exit(1)
