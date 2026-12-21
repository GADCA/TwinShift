"""Merge local desktop entries, selected UI preferences and the OpenAI HTTPS alias."""
import json
import os
import re
import sqlite3
import sys
import time
import tomllib
import tempfile
from contextlib import closing
from pathlib import Path

ROOT = Path.home() / ".chatgpt-switcher"
HOMES = {"A": Path.home() / ".codex", "B": ROOT / "B/home"}
STORE = ".codex-global-state.sqlite"
KEYS = ("local-projects", "project-order")
FIELDS = {"id", "name", "rootPaths", "createdAt", "updatedAt"}
MAP = "app-server-project-id-by-legacy-project-id-by-host"
UI = {"appearanceTheme", "codeFontSize", "sansFontSize", "conversationDetailMode",
      "followUpQueueMode", "localeOverride", "show-context-window-usage", "toys-confetti-enabled"}
HTTPS_ALIAS = """[model_providers.openai_https]
name = "OpenAI"
wire_api = "responses"
requires_openai_auth = true
supports_websockets = false
"""
HTTPS_SETTINGS = tomllib.loads(HTTPS_ALIAS)["model_providers"]["openai_https"]


def require(ok):
    if not ok:
        raise ValueError("Unexpected desktop state")


def check_path(path):
    require(not path.is_symlink() and not path.is_junction())


def connect(home, write=False):
    path = home / STORE
    for p in (home, path):
        check_path(p)
    require(path.stat().st_nlink == 1)
    mode = "rw" if write else "ro"
    con = sqlite3.connect(path.as_uri() + "?mode=" + mode, uri=True,
                          isolation_level=None, timeout=3)
    con.execute("PRAGMA trusted_schema=OFF")
    con.execute("BEGIN IMMEDIATE" if write else "BEGIN")
    require(con.execute("SELECT type,name FROM sqlite_master WHERE type IN "
                        "('table','view','trigger')").fetchall() == [('table','settings')])
    return con


def read(con):
    return dict(con.execute("SELECT key,value FROM settings WHERE scope='global' "
                            "AND key IN ('local-projects','project-order')"))


def decode(rows):
    projects = json.loads(rows.get(KEYS[0], "{}"))
    order = json.loads(rows.get(KEYS[1], "[]"))
    require(isinstance(projects, dict) and isinstance(order, list))
    require(all(isinstance(i, str) for i in order))
    require(all(isinstance(p, dict) and p.get("id") == i for i, p in projects.items()))
    return projects, list(dict.fromkeys(order + list(projects)))


def local(project):
    if not project or set(project) != FIELDS:
        return False
    roots = project["rootPaths"]
    return (re.fullmatch(r"(?:local-[0-9a-f]{32}|[0-9a-f-]{36})", project["id"])
            and isinstance(project["name"], str) and isinstance(roots, list)
            and roots and all(isinstance(p, str) and re.match(r"^[a-zA-Z]:[\\/]", p)
                              for p in roots)
            and all(isinstance(project[k], int) for k in ("createdAt", "updatedAt")))


def merge(source, target, retired, prefer_source):
    incoming, order = decode(source)
    projects, current = decode(target)
    def paths(p):
        return tuple(os.path.normcase(os.path.normpath(x)) for x in p["rootPaths"])
    known = {paths(p) for p in projects.values() if local(p)}
    accepted = []
    for key in order:
        item = incoming.get(key)
        if not local(item):
            continue
        old = projects.get(key)
        if old is None:
            if key in retired or paths(item) in known:
                continue
        elif not local(old):
            continue
        elif item["updatedAt"] <= old["updatedAt"]:
            accepted.append(key)
            continue
        projects[key] = item
        known.add(paths(item))
        accepted.append(key)
    if not accepted:
        return target
    # Preserve the other profile's non-local and private entries.
    sequence = list(dict.fromkeys(accepted + current if prefer_source else current + accepted))
    result = target.copy()
    for key, obj in zip(KEYS, (projects, sequence)):
        if key not in target or json.loads(target[key]) != obj:
            result[key] = json.dumps(obj, ensure_ascii=False, separators=(",", ":"))
    return result


def apply(con, rows):
    for key in KEYS:
        if key in rows:
            con.execute("INSERT INTO settings(scope,key,value) VALUES('global',?,?) "
                        "ON CONFLICT(scope,key) DO UPDATE SET value=excluded.value", (key, rows[key]))
        else:
            con.execute("DELETE FROM settings WHERE scope='global' AND key=?", (key,))
    require(read(con) == rows and con.execute("PRAGMA quick_check").fetchone() == ("ok",))
    con.commit()


def save(profile, before, after):
    folder = ROOT / "backups"
    folder.mkdir(exist_ok=True)
    check_path(folder)
    file = folder / f"{profile}-{time.time_ns()}.json"
    with file.open("x", encoding="utf8") as out:
        json.dump({"before": before, "after": after}, out, ensure_ascii=False)
        out.flush()
        os.fsync(out.fileno())
    return file


def replace_config(path, original, result):
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as tmp:
        tmp.write(result)
        tmp.flush()
        os.fsync(tmp.fileno())
    try:
        require(path.read_bytes() == original)
        os.replace(tmp.name, path)
    finally:
        Path(tmp.name).unlink(missing_ok=True)


def save_config(profile, kind, path, original, result):
    folder = ROOT / "backups" / profile
    check_path(folder.parent)
    check_path(folder)
    folder.mkdir(exist_ok=True, parents=True)
    with (folder / f"{kind}-{time.time_ns()}.bak").open("xb") as out:
        out.write(original)
        out.flush()
        os.fsync(out.fileno())
    replace_config(path, original, result)


def ensure_https_alias(profile):
    """Old threads reference a provider ID even when the default is different."""
    other = "B" if profile == "A" else "A"
    src, dst = (HOMES[k] / "config.toml" for k in (other, profile))
    for path in (ROOT, ROOT / "B", src.parent, dst.parent, src, dst):
        check_path(path)
    if not src.exists() or not dst.exists():
        return False
    original = dst.read_bytes()
    desired = tomllib.loads(original.decode("utf-8-sig"))
    if "openai_https" in desired.get("model_providers", {}):
        return False
    incoming = tomllib.loads(src.read_text("utf-8-sig"))
    alias = incoming.get("model_providers", {}).get("openai_https")
    # Only recognize the exact local preset. Never import URLs, headers or auth.
    if alias != HTTPS_SETTINGS or alias["requires_openai_auth"] is not True or alias["supports_websockets"] is not False:
        return False
    if any("openai_base_url" in cfg or "chatgpt_base_url" in cfg for cfg in (incoming, desired)):
        return False
    require(dst.stat().st_nlink == 1)
    newline = b"\r\n" if b"\r\n" in original else b"\n"
    result = original + newline + HTTPS_ALIAS.encode().replace(b"\n", newline)
    desired.setdefault("model_providers", {})["openai_https"] = HTTPS_SETTINGS
    try:
        parsed = tomllib.loads(result.decode("utf-8-sig"))
    except tomllib.TOMLDecodeError:
        # A sealed inline model_providers table cannot be extended by appending.
        return False
    require(parsed == desired)
    save_config(profile, "provider", dst, original, result)
    return True


def desktop(other, profile):
    """Edit simple desktop keys only. Verify all other parsed settings are identical."""
    src, dst = (HOMES[x] / "config.toml" for x in (other, profile))
    if not src.exists() or not dst.exists():
        return
    check_path(src)
    check_path(dst)
    require(dst.stat().st_nlink == 1)
    incoming = tomllib.loads(src.read_text("utf-8-sig")).get("desktop", {})
    original = dst.read_bytes()
    text = original.decode("utf8")
    desired = tomllib.loads(text.lstrip("\ufeff"))
    current = desired.get("desktop", {})
    changes = {k: v for k,v in incoming.items() if k in UI and type(v) in (bool, int, str)
               and v != current.get(k)}
    if not changes:
        return
    newline = "\r\n" if "\r\n" in text else "\n"
    match = re.search(r"(?m)^\[desktop\][ \t]*\r?\n", text)
    if not match and "desktop" in desired:
        return
    start = match.end() if match else len(text)
    stop = text.find("\n[", start - 1)
    stop = stop + 1 if stop >= 0 else len(text)
    section = text[start:stop]
    prefix = "" if match else newline + "[desktop]" + newline
    for k,v in changes.items():
        line = k + " = " + json.dumps(v, ensure_ascii=False)
        if k in current:
            section = re.sub(r"(?m)^[ \t]*" + re.escape(k) + r"[ \t]*=[^\r\n]*",
                             lambda _: line, section)
        else:
            prefix += line + newline
    desired.setdefault("desktop", {}).update(changes)
    result = text[:start] + prefix + section + text[stop:]
    if tomllib.loads(result.lstrip("\ufeff")) != desired:
        return
    save_config(profile, "config", dst, original, result.encode("utf8"))


def sync(profile, launched=True):
    other = "B" if profile == "A" else "A"
    check_path(ROOT)
    check_path(ROOT / "B")
    ensure_https_alias(profile)
    if not all((home / STORE).is_file() for home in HOMES.values()):
        return 0  # Fresh installation, let the official app initialize its profile.
    marker = ROOT / "last-profile"
    check_path(marker)
    previous = marker.read_text("ascii") if marker.exists() else "A"
    with closing(connect(HOMES[other])) as src:
        incoming = read(src)
    with closing(connect(HOMES[profile], True)) as dst:
        before = read(dst)
        mappings = dst.execute("SELECT value FROM settings WHERE scope='global' AND key=?", (MAP,)).fetchone()
        retired = set()
        if mappings:
            for host, mapping in json.loads(mappings[0]).items():
                if host.startswith("local:"):
                    retired.update(mapping)
        after = merge(incoming, before, retired, previous == other)
        if after != before:
            save(profile, before, after)
            apply(dst, after)
    if previous == other:
        desktop(other, profile)
    if launched:
        marker.write_text(profile, encoding="ascii")
    return len(decode(after)[0])


def undo(profile):
    # Restore only a known post-sync state. Never overwrite subsequent edits.
    folder = ROOT / "backups"
    check_path(folder)
    latest = max(folder.glob(profile + "-*.json"))
    data = json.loads(latest.read_text(encoding="utf8"))
    with closing(connect(HOMES[profile], True)) as dst:
        current = read(dst)
        require(current == data["after"])
        decode(data["before"])
        apply(dst, data["before"])
    latest.rename(latest.with_suffix(".restored"))


def undo_ui(profile):
    folder = ROOT / "backups" / profile
    check_path(folder)
    last = max(folder.glob("config-*.bak"))
    config = HOMES[profile] / "config.toml"
    check_path(config)
    current, backup = config.read_bytes(), last.read_bytes()
    def without_ui(raw):
        values = tomllib.loads(raw.decode("utf-8-sig"))
        desktop_values = values.pop("desktop", {})
        return values, {k: v for k, v in desktop_values.items() if k not in UI}
    require(without_ui(current) == without_ui(backup))
    with last.with_suffix(".pre-restore").open("xb") as out:
        out.write(current)
    replace_config(config, current, backup)
    last.rename(last.with_suffix(".restored"))


if __name__ == "__main__":
    try:
        profile = sys.argv[1]
        require(profile in HOMES)
        if sys.argv[2:] == ["--undo-ui"]:
            undo_ui(profile)
        elif sys.argv[2:] == ["--repair-provider"]:
            print("Added openai_https" if ensure_https_alias(profile) else "No change")
        elif sys.argv[2:] == ["--undo"]:
            undo(profile)
        elif sys.argv[2:] == ["--prepare"]:
            sync(profile, launched=False)
        elif sys.argv[2:] == ["--mark"]:
            check_path(ROOT)
            marker = ROOT / "last-profile"
            check_path(marker)
            marker.write_text(profile, encoding="ascii")
        else:
            require(len(sys.argv) == 2)
            sync(profile)
    except Exception:
        sys.exit(1)
