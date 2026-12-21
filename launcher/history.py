"""Offline transfer of local Codex threads only. Keep native ownership and access checks."""
import hashlib
import json
import os
import re
import shutil
import sqlite3
import sys
import time
from contextlib import closing
from pathlib import Path


STATE = "state_5.sqlite"
PAGES = "thread_history_1.sqlite"
DESKTOP = ".codex-global-state.sqlite"
TABLES = {
    "threads": "id", "thread_dynamic_tools": "thread_id",
    "thread_attachments": "thread_id", "thread_spawn_edges": "child_thread_id",
    "thread_read_receipts": "thread_id",
}
HISTORY = ("thread_turns", "thread_items", "thread_realtime_items", "thread_history_projection_state")
MAPS = ("thread-project-assignments", "thread-project-membership-host-ids")
LISTS = ("pinned-thread-ids", "projectless-thread-ids")
ID = re.compile("[a-f0-9-]{36}")


class Conflict(Exception):
    pass


def require(test):
    if not test:
        raise Conflict()


def plain(path):
    require(not path.is_symlink() and not path.is_junction())
    return path


def safe(root, rel):
    rel = Path(rel)
    require(not rel.anchor and ".." not in rel.parts and ":" not in str(rel))
    for part in rel.parts:
        root = plain(root / part)
    return root


def write_json(path, value):
    tmp = path.with_suffix(".writing")
    with tmp.open("x", encoding="utf8") as out:
        json.dump(value, out, separators=(",", ":"))
        out.flush()
        os.fsync(out.fileno())
    os.replace(tmp, path)


def read_json(path):
    return json.loads(path.read_bytes()) if path.is_file() else {}


def stamp(p):
    s = p.stat()
    return [s.st_size, s.st_mtime_ns]


def digest(p):
    with p.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def uri(p, mode="ro"):
    return plain(p).as_uri() + "?mode=" + mode


def settings(c, schema):
    values = {}
    for k in MAPS + LISTS:
        row = c.execute(f"SELECT value FROM {schema}.settings WHERE scope='global' AND key=?", (k,)).fetchone()
        values[k] = json.loads(row[0]) if row else ({} if k in MAPS else [])
        require(isinstance(values[k], dict if k in MAPS else list))
    return values


def scan(c, state, root, ui, cache, skip):
    result = {}
    for row in c.execute(f"SELECT id,rollout_path,archived,name,title,is_pinned,creator_account_id,"
                         f"creator_user_id,project_id,thread_section_id FROM {state}.threads"):
        i, raw, archived, name, title, pin, account, user, project, section = row
        if i in skip:
            continue
        require(ID.fullmatch(i) and not project)
        path = Path(raw.removeprefix("\\\\?\\"))
        rel = path.relative_to(root)
        require(rel.parts[0] == ("archived_sessions" if archived else "sessions"))
        require(i in rel.name and rel.name.startswith("rollout-"))
        file = safe(root, rel)
        if not file.is_file() and rel.suffix == ".jsonl":
            file = plain(Path(str(file) + ".zst"))
        require(file.is_file())
        stat = stamp(file)
        key = str(file.relative_to(root))
        old = cache.get(key)
        sha = old[1] if old and old[0] == stat else digest(file)
        require(stat == stamp(file))
        cache[key] = [stat, sha]
        attrs = [name, title, pin, account, user, section, archived,
                 *[ui[k].get(i) for k in MAPS], *[i in ui[k] for k in LISTS]]
        meta = hashlib.sha256(json.dumps(attrs, sort_keys=True).encode()).hexdigest()
        result[i] = (sha + meta, key, str(rel), stat, (account, user))
    return result


class BothEdited(Conflict):
    pass


def choose(src, dst, baseline):
    changed = []
    for i, item in src.items():
        prior = baseline.get(i)
        if i not in dst:
            # Never resurrect a deleted copy or propagate a deletion.
            if not prior:
                changed.append(i)
            continue
        require(item[4] == dst[i][4])
        if item[0] == dst[i][0]:
            baseline[i] = item[0]
        elif item[0] != prior:
            if not prior or dst[i][0] != prior:
                raise BothEdited()
            changed.append(i)
    return changed


def update_ui(c, changed, src, dst):
    row = c.execute("SELECT value FROM ui.settings WHERE scope='global' "
                    "AND key='local-projects'").fetchone()
    allowed = set(json.loads(row[0])) if row else set()
    for k in MAPS + LISTS:
        value = dst[k].copy()
        if k in MAPS:
            for i in changed:
                v = src[k].get(i)
                if v is None:
                    value.pop(i, None)
                elif (k == MAPS[0] and v.get("projectKind") == "local" and v.get("projectId") in allowed
                      or k == MAPS[1] and v == "local"):
                    value[i] = v
        else:
            value = [i for i in value if i not in changed] + [i for i in src[k] if i in changed]
        if value != dst[k]:
            c.execute("INSERT INTO ui.settings(scope,key,value) VALUES('global',?,?) "
                      "ON CONFLICT(scope,key) DO UPDATE SET value=excluded.value",
                      (k, json.dumps(value, separators=(",", ":"))))


def backup_rows(c, ids, fresh):
    # Snapshot just the affected rows. Leave enrollment, credentials, providers and jobs in place.
    c.execute("CREATE TABLE bak.ids(id TEXT PRIMARY KEY)")
    c.executemany("INSERT INTO bak.ids VALUES(?)", [(i,) for i in ids])
    c.execute("CREATE TABLE bak.settings AS SELECT * FROM ui.settings WHERE scope='global' "
              "AND key IN (?,?,?,?)", MAPS + LISTS)
    for db, tables in [("main",TABLES),("pages",{k:"thread_id" for k in HISTORY})]:
        if db == "pages" and fresh:
            continue
        for table, key in tables.items():
            c.execute(f"CREATE TABLE bak.{table} AS SELECT * FROM {db}.{table} WHERE {key} IN bak.ids")
    require(c.execute("PRAGMA bak.quick_check").fetchone() == ("ok",))


def transfer(c, src, dst, ids, fresh):
    require(not c.execute("SELECT 1 FROM origin.threads WHERE id IN bak.ids AND thread_section_id "
                          "IS NOT NULL AND thread_section_id NOT IN (SELECT id FROM main.thread_sections)").fetchone())
    for db, source, tables in [("main", "origin", TABLES),
                               ("pages", "history", {k:"thread_id" for k in HISTORY})]:
        for table, key in tables.items():
            where = f"{key} IN bak.ids"
            if fresh and db == "pages":
                continue
            if table == "threads":
                columns = [v[1] for v in c.execute("PRAGMA main.table_info(threads)")]
                require(columns == [v[1] for v in c.execute("PRAGMA origin.table_info(threads)")])
                require(all(re.fullmatch("[a-z0-9_]+", x) for x in columns))
                updates = ",".join(f"{k}=excluded.{k}" for k in columns
                                   if k not in ("id","creator_user_id","creator_account_id"))
                c.execute("INSERT INTO main.threads SELECT * FROM origin.threads WHERE id IN bak.ids "
                          "ON CONFLICT(id) DO UPDATE SET " + updates)
                c.executemany("UPDATE main.threads SET rollout_path=? WHERE id=?",
                              [(str(dst / src[i][2]), i) for i in ids])
            else:
                c.execute(f"DELETE FROM {db}.{table} WHERE {where}")
                c.execute(f"INSERT INTO {db}.{table} SELECT * FROM {source}.{table} WHERE {where}")


PASTES = "attachments/pasted-text-attachments.json"


def paste_plan(source, target):
    """Rebase local pasted-text references. Never forward the cleanup queue."""
    data = read_json(safe(source, PASTES))
    if not data:
        return [], None
    saved = read_json(safe(target, PASTES)) or {
        "attachmentPaths":[], "pendingRemovalPaths":[], "textExcerptsByPath":{}}
    known = set(saved["attachmentPaths"] + saved["pendingRemovalPaths"])
    extra = []
    for raw in data["attachmentPaths"]:
        path = Path(raw.removeprefix("\\\\?\\"))
        if raw in data["pendingRemovalPaths"] or not path.is_relative_to(source / "attachments"):
            continue
        rel = path.relative_to(source)
        if len(rel.parts) != 3 or not ID.fullmatch(path.parent.name) or path.suffix != ".txt":
            continue
        dest = safe(target, rel)
        if str(dest) in known or dest.exists() or not safe(source, rel).is_file():
            continue
        saved["attachmentPaths"].append(str(dest))
        known.add(str(dest))
        if raw in data["textExcerptsByPath"]:
            saved["textExcerptsByPath"][str(dest)] = data["textExcerptsByPath"][raw]
        extra.append(str(rel))
    return extra,saved


def stage(folder, source, target, src, dst, ids, pastes):
    moves = []
    def plan(rel, old, sha, data=None):
        final = safe(target, rel)
        if old != rel:
            require(not final.exists())
        tmp = folder / "new" / rel
        tmp.parent.mkdir(parents=True, exist_ok=True)
        if data is None:
            shutil.copy2(safe(source, rel), tmp)
        else:
            tmp.write_bytes(data)
        require(digest(tmp) == sha)
        moves.append([rel, old, sha])
    for i in ids:
        item = src[i]
        old = dst.get(i)
        if not old or item[0][:64] != old[0][:64] or item[1] != old[1]:
            plan(item[1], old[1] if old else None, item[0][:64])
    index = "session_index.jsonl"
    if safe(source,index).exists():
        current = safe(target,index)
        previous = current.read_bytes() if current.exists() else b""
        lines = {}
        for line in (source/index).read_bytes().splitlines():
            if line.strip():
                key = json.loads(line).get("id")
                if key in ids:
                    lines[key] = line
        existing = set(previous.splitlines())
        extra = [line for line in lines.values() if line not in existing]
        if extra:
            data = previous.rstrip(b"\r\n") + (b"\n" if previous else b"") + b"\n".join(extra) + b"\n"
            plan(index, index if current.exists() else None, hashlib.sha256(data).hexdigest(), data)
    extra, saved = pastes
    if extra:
        for rel in extra:
            plan(rel,None,digest(source/rel))
        data = json.dumps(saved,ensure_ascii=False,separators=(",",":")).encode()
        plan(PASTES,PASTES if (target/PASTES).exists() else None,hashlib.sha256(data).hexdigest(),data)
    for sub in ("generated_images",):
        for file in plain(source / sub).glob("*/*"):
            if file.parent.name not in ids or not file.is_file():
                continue
            rel = str(file.relative_to(source))
            if not safe(target, rel).exists():
                plan(rel, None, digest(safe(source,rel)))
    return moves


def install(folder, target, moves):
    for rel, old, sha in moves:
        if old:
            backup = folder / "old" / old
            backup.parent.mkdir(parents=True, exist_ok=True)
            safe(target,old).rename(backup)
        final = safe(target,rel)
        final.parent.mkdir(parents=True, exist_ok=True)
        (folder / "new" / rel).rename(final)


def revert_files(folder, target, moves):
    for rel, old, sha in reversed(moves):
        final = safe(target,rel)
        tmp = safe(folder / "new",rel)
        if not tmp.exists() and final.is_file():
            require(digest(final) == sha)
            tmp.parent.mkdir(parents=True,exist_ok=True)
            final.rename(tmp)
        if old and safe(folder / "old",old).exists():
            (folder / "old" / old).rename(safe(target,old))


def sync(base, homes, profile, skip=()):
    other = "A" if profile == "B" else "B"
    source, target = plain(homes[other]), plain(homes[profile])
    vault = plain(plain(base) / "history")
    vault.mkdir(exist_ok=True)
    pending = vault / "pending.json"
    require(not pending.exists())
    if not all((root / name).is_file() for root in (source, target) for name in (STATE, DESKTOP)) \
            or not (source / PAGES).exists():
        require(not (vault/"common.json").exists())
        return 0
    marker = vault / "common.json"
    saved = read_json(plain(marker))
    cache = read_json(plain(vault / "cache.json"))
    common = saved.copy()
    with closing(sqlite3.connect(uri(target/STATE,"rw"), uri=True, isolation_level=None,
                                 timeout=4)) as c:
        c.execute("PRAGMA trusted_schema=OFF")
        c.execute("PRAGMA foreign_keys=ON")
        for alias, u in (("origin",uri(source/STATE)),("history",uri(source/PAGES)),
                         ("sourceui",uri(source/DESKTOP)),("ui",uri(target/DESKTOP,"rw"))):
            c.execute(f"ATTACH ? AS {alias}",(u,))
        require(c.execute("SELECT max(version) FROM main._sqlx_migrations").fetchone()==(64,))
        require(c.execute("SELECT version,checksum FROM main._sqlx_migrations").fetchall() ==
                c.execute("SELECT version,checksum FROM origin._sqlx_migrations").fetchall())
        left, right = settings(c,"sourceui"), settings(c,"ui")
        src = scan(c,"origin",source,left,cache.setdefault(other,{}),skip)
        dst = scan(c,"main",target,right,cache.setdefault(profile,{}),skip)
        ids = set(choose(src,dst,common))
        pastes = paste_plan(source,target)
        if not ids and not pastes[0]:
            if common != saved:
                write_json(marker,common)
            write_json(vault/"cache.json",cache)
            return 0
        versions = {schema:c.execute(f"PRAGMA {schema}.data_version").fetchone()
                    for schema in ("main","ui","origin","sourceui","history")}
        folder = vault / (profile + "-" + str(time.time_ns()))
        folder.mkdir()
        fresh = not (target / PAGES).exists()
        if fresh:
            require(not dst)
            with closing(sqlite3.connect(uri(source/PAGES),uri=True)) as original, \
                    closing(sqlite3.connect(folder/PAGES)) as copy:
                original.backup(copy)
                for table in HISTORY:
                    copy.execute(f"DELETE FROM {table} WHERE thread_id NOT IN (" +
                                 ",".join("?" for i in ids) + ")",tuple(ids))
                copy.commit()
        moves = stage(folder,source,target,src,dst,ids,pastes)
        write_json(folder/"before.json",saved)
        write_json(folder/"change.json",{"fresh":fresh, "moves":moves,
                                         "after":{i:src[i][0] for i in ids}})
        write_json(pending,folder.name)
        try:
            if fresh:
                (folder/PAGES).rename(target/PAGES)
            c.execute("ATTACH ? AS pages",(uri(target/PAGES,"rw"),))
            c.execute("ATTACH ? AS bak",(str(folder/"before.sqlite"),))
            require(c.execute("SELECT version,checksum FROM history._sqlx_migrations").fetchall() ==
                    c.execute("SELECT version,checksum FROM pages._sqlx_migrations").fetchall())
            versions["pages"] = c.execute("PRAGMA pages.data_version").fetchone()
            c.execute("BEGIN IMMEDIATE")
            backup_rows(c,ids,fresh)
            c.commit()
            c.execute("BEGIN IMMEDIATE")
            require(all(c.execute(f"PRAGMA {schema}.data_version").fetchone()==v
                        for schema,v in versions.items()))
            transfer(c,src,target,ids,fresh)
            update_ui(c,ids,left,right)
            for i in ids:
                require(stamp(source / src[i][1]) == src[i][3])
                if i in dst:
                    require(stamp(target / dst[i][1]) == dst[i][3])
            require(not c.execute("PRAGMA main.foreign_key_check(threads)").fetchone())
            install(folder,target,moves)
            check = scan(c,"main",target,settings(c,"ui"),cache[profile],skip)
            for i in ids:
                require(check[i][0] == src[i][0])
                common[i] = src[i][0]
            c.commit()
        except BaseException:
            c.rollback()
            c.close()
            revert_files(folder,target,moves)
            if fresh and (target/PAGES).exists() and not (folder/PAGES).exists():
                (target/PAGES).rename(folder/PAGES)
            pending.rename(folder/"failed.json")
            raise
        write_json(marker,common)
        write_json(vault/"cache.json",cache)
        pending.rename(folder/"complete.json")
        return len(ids)


def undo(base, homes, profile):
    vault = plain(base / "history")
    pending = vault / "pending.json"
    require(not pending.exists())
    folder = max((p.parent for p in vault.glob("[AB]-*/complete.json")),
                 key=lambda p: int(p.name[2:]))
    require(folder.name.startswith(profile+"-"))
    change = read_json(folder/"change.json")
    target = plain(homes[profile])
    common = read_json(vault/"common.json")
    with closing(sqlite3.connect(uri(target/STATE,"rw"),uri=True,isolation_level=None)) as c:
        c.execute("PRAGMA foreign_keys=ON")
        c.execute("PRAGMA trusted_schema=OFF")
        for alias,path,mode in [("ui",target/DESKTOP,"rw"),("pages",target/PAGES,"rw"),
                                ("bak",folder/"before.sqlite","ro")]:
            c.execute(f"ATTACH ? AS {alias}",(uri(path,mode),))
        ids = {r[0] for r in c.execute("SELECT id FROM bak.ids")}
        after = change.get("after", common)
        actual = scan(c,"main",target,settings(c,"ui"),{},set())
        require(all(actual[i][0] == after[i] for i in ids))
        if change["fresh"]:
            require(set(actual)==ids)
        for rel,old,sha in change["moves"]:
            require(digest(safe(target,rel)) == sha)
            if old:
                require(safe(folder/"old",old).is_file())
        write_json(pending,folder.name)
        c.execute("BEGIN IMMEDIATE")
        for alias,tables in [("main",TABLES),("pages",{k:"thread_id" for k in HISTORY})]:
            if alias=="pages" and change["fresh"]:
                continue
            for table,key in reversed(list(tables.items())):
                c.execute(f"DELETE FROM {alias}.{table} WHERE {key} IN bak.ids")
            for table in tables:
                c.execute(f"INSERT INTO {alias}.{table} SELECT * FROM bak.{table}")
        if ids:
            before = settings(c,"bak")
            present = settings(c,"ui")
            for key in MAPS+LISTS:
                if key in MAPS:
                    updated = {i:v for i,v in present[key].items() if i not in ids}
                    updated.update({i:v for i,v in before[key].items() if i in ids})
                else:
                    updated = [i for i in present[key] if i not in ids]
                    updated.extend(i for i in before[key] if i in ids)
                if updated != present[key]:
                    c.execute("INSERT INTO ui.settings(scope,key,value) VALUES('global',?,?) "
                              "ON CONFLICT(scope,key) DO UPDATE SET value=excluded.value",
                              (key,json.dumps(updated,separators=(",",":"))))
        revert_files(folder,target,change["moves"])
        c.commit()
    if change["fresh"]:
        for suffix in ("","-wal","-shm"):
            file = target/(PAGES+suffix)
            if file.exists():
                file.rename(folder/file.name)
    write_json(vault/"common.json",read_json(folder/"before.json"))
    write_json(vault/"cache.json",{})
    (folder/"complete.json").rename(folder/"restored.json")
    pending.rename(folder/"undo.json")


if __name__ == "__main__":
    try:
        home = Path.home()
        base = plain(home/".chatgpt-switcher")
        homes = {"A": home/".codex", "B": plain(base/"B")/"home"}
        profile = sys.argv[1]
        require(profile in homes)
        if sys.argv[2:] == ["--undo"]:
            undo(base,homes,profile)
        else:
            require(len(sys.argv)==2)
            sync(base,homes,profile)
    except BothEdited:
        sys.exit(22)
    except Exception:
        sys.exit(21)
