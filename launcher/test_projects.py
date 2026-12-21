"""Exercises the launch helper exclusively on disposable local data."""
from pathlib import Path
import json
import sqlite3
import tempfile
import tomllib
import unittest
import uuid
from unittest.mock import patch

import projects as p


class TestProjects(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        t = Path(tmp.name)
        homes = {"A": t / "main", "B": t / "B/home"}
        overrides = patch.multiple(p, ROOT=t, HOMES=homes)
        overrides.start()
        self.addCleanup(overrides.stop)
        for folder in homes.values():
            folder.mkdir(parents=True)
            with self.connection(folder) as db:
                db.execute("CREATE TABLE settings(scope TEXT,key TEXT,value TEXT,PRIMARY KEY(scope,key))")
                db.execute("INSERT INTO settings VALUES ('global','local-projects','{}')")
                db.execute("INSERT INTO settings VALUES ('other','local-projects','private')")

    def connection(self, folder):
        db = sqlite3.connect(folder / p.STORE)
        self.addCleanup(db.close)
        return db

    def get(self, profile):
        return p.read(self.connection(p.HOMES[profile]))

    def set_projects(self, profile, *items):
        with self.connection(p.HOMES[profile]) as db:
            p.apply(db, {p.KEYS[0]: json.dumps({v["id"]:v for v in items}),
                         p.KEYS[1]: json.dumps([v["id"] for v in items])})

    def project(self, path):
        return dict(id=str(uuid.uuid4()), name="示例", rootPaths=[path], createdAt=1, updatedAt=1)

    def test_roundtrips(self):
        one, two = self.project(r"C:\示例项目"), self.project(r"D:\B")
        self.set_projects("A", one)
        initial = self.get("A")
        self.assertEqual(p.sync("B"), 1)
        self.assertEqual(initial, self.get("A"))
        one.update(name="改名", updatedAt=2)
        self.set_projects("B", two, one)
        for _ in range(3):
            for profile in "AB":
                self.assertEqual(p.sync(profile), 2)
                items, order = p.decode(self.get(profile))
                self.assertEqual(order, [two["id"], one["id"]])
                self.assertEqual(items[one["id"]], one)
                with self.connection(p.HOMES[profile]) as db:
                    self.assertEqual(db.execute("SELECT value FROM settings WHERE scope='other'").fetchone(), ("private",))
        self.assertEqual(len(list((p.ROOT/"backups").glob("*.json"))), 2)

    def test_private_and_rollback(self):
        clean = self.project(r"C:\Work")
        self.set_projects("A", clean, self.project(r"\\server\share"),
                          dict(self.project(r"C:\Private"), chatGptBacking={}))
        before = self.get("B")
        self.assertEqual(p.sync("B"), 1)
        p.undo("B")
        self.assertEqual(before, self.get("B"))
        p.sync("B")
        self.set_projects("B", self.project(r"D:\subsequent"))
        with self.assertRaises(ValueError):
            p.undo("B")

    def test_invalid_input(self):
        before = self.get("A")
        with self.connection(p.HOMES["B"]) as db:
            db.execute("UPDATE settings SET value='invalid'")
        with self.assertRaises(ValueError):
            p.sync("A")
        self.assertEqual(before, self.get("A"))

    def test_provider_repair_on_same_profile_and_switch(self):
        a, b = (p.HOMES[k] / "config.toml" for k in "AB")
        a.write_text('model_provider = "openai_https"\n' + p.HTTPS_ALIAS +
                     '[model_providers.private]\nenv_key = "PRIVATE"\n[desktop]\nsansFontSize = 20\n')
        original = b'\xef\xbb\xbf# keep\r\ncli_auth_credentials_store = "file"\r\nmodel = "local"'
        b.write_bytes(original)
        (p.ROOT / "last-profile").write_text("B")
        p.sync("B", launched=False)
        after = b.read_bytes()
        self.assertTrue(after.startswith(original + b"\r\n"))
        self.assertEqual(tomllib.loads(after.decode("utf-8-sig")), {
            "cli_auth_credentials_store": "file", "model": "local",
            "model_providers": {"openai_https": p.HTTPS_SETTINGS}})
        p.sync("B")
        self.assertEqual(b.read_bytes(), after)
        self.assertEqual([f.read_bytes() for f in (p.ROOT / "backups/B").glob("provider-*.bak")],
                         [original])
        (p.ROOT / "last-profile").write_text("A")
        p.sync("B")
        p.undo_ui("B")
        self.assertEqual(b.read_bytes(), after)
        a.write_text('model_provider = "openai"\n')
        p.sync("A")
        self.assertEqual(tomllib.loads(a.read_text())["model_providers"]["openai_https"], p.HTTPS_SETTINGS)

    def test_provider_isolation(self):
        a, b = (p.HOMES[k] / "config.toml" for k in "AB")
        custom = p.HTTPS_ALIAS + 'base_url = "https://example.invalid"\n'
        for source, target in [(custom, ""), (p.HTTPS_ALIAS, custom),
                               (p.HTTPS_ALIAS, "model_providers = {}"),
                               (p.HTTPS_ALIAS.replace("true", "1"), ""),
                               ('[model_providers.other]\nname="other"', ""),
                               (p.HTTPS_ALIAS, 'openai_base_url = "https://example.invalid"')]:
            a.write_text(source)
            b.write_text(target)
            self.assertFalse(p.ensure_https_alias("B"))
            self.assertEqual(b.read_text(), target)
            self.assertEqual(a.read_text(), source)
        self.assertFalse((p.ROOT / "backups").exists())

    def test_desktop(self):
        a,b = (p.HOMES[k] / "config.toml" for k in "AB")
        original = 'cli_auth_credentials_store = "file"\n[plugins]\nexample = true\n'
        a.write_text('model = "test"\n[desktop]\nsansFontSize = 16\nother = true\n[features]\nx = false\n')
        b.write_text(original)
        p.sync("B")
        self.assertEqual(tomllib.loads(b.read_text()), {**tomllib.loads(original), "desktop":{"sansFontSize":16}})
        snap = next((p.ROOT/"backups/B").glob("*.bak"))
        self.assertEqual(snap.read_text(),original)
        b.write_text(b.read_text().replace("16","18"))
        p.sync("A")
        self.assertEqual(tomllib.loads(a.read_text()), {"model":"test","desktop":{"sansFontSize":18,"other":True},"features":{"x":False}})
        p.undo_ui("B")
        self.assertEqual(b.read_text(), original)
        a.write_text(a.read_text().replace("test","changed"))
        with self.assertRaises(ValueError):
            p.undo_ui("A")


if __name__ == "__main__":
    unittest.main()
