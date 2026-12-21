"""Exercise transfers on disposable schemas. No installed client or profile needed."""
import json
from contextlib import closing
from pathlib import Path
import sqlite3
import tempfile
import unittest
import uuid
from unittest.mock import patch

import history as hs
import projects


SCHEMAS = {
    hs.STATE: """
        CREATE TABLE threads(id TEXT PRIMARY KEY,rollout_path TEXT,created_at,updated_at,
            source,model_provider,cwd,title,sandbox_policy,approval_mode,creator_user_id,
            archived DEFAULT 0,name,is_pinned,creator_account_id,project_id,thread_section_id);
        CREATE TABLE thread_sections(id);
        CREATE TABLE thread_dynamic_tools(thread_id);
        CREATE TABLE thread_attachments(thread_id);
        CREATE TABLE thread_spawn_edges(child_thread_id);
        CREATE TABLE thread_read_receipts(thread_id);
    """,
    hs.PAGES: """
        CREATE TABLE thread_turns(thread_id,turn_id,rollout_ordinal,status);
        CREATE TABLE thread_items(thread_id);
        CREATE TABLE thread_realtime_items(thread_id);
        CREATE TABLE thread_history_projection_state(thread_id);
    """,
    hs.DESKTOP: "CREATE TABLE settings(scope,key,value,PRIMARY KEY(scope,key));",
}


class TestHistory(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name)
        self.homes = {k:self.base/k for k in "AB"}
        for home in self.homes.values():
            home.mkdir()
            for name in (hs.STATE,hs.PAGES,hs.DESKTOP):
                if home == self.homes["B"] and name == hs.PAGES:
                    continue
                with closing(sqlite3.connect(home/name)) as dst:
                    dst.executescript(SCHEMAS[name])
                    if name==hs.DESKTOP:
                        dst.execute("insert into settings values('global','local-projects',?)",
                                    (json.dumps({"p":{}}),))
                    else:
                        dst.execute("CREATE TABLE _sqlx_migrations(version,description,success,checksum,execution_time)")
                        dst.execute("insert into _sqlx_migrations(version,description,success,checksum,execution_time)"
                                    "values (64,'test',1,X'01',0)")
                    dst.commit()
            (home/"auth.json").write_text(home.name)
        self.i=str(uuid.uuid4())
        self.rel=Path("sessions")/("rollout-"+self.i+".jsonl")
        self.add("A")

    def add(self,profile):
        home=self.homes[profile]
        (home/"sessions").mkdir(exist_ok=True)
        (home/self.rel).write_text("first")
        with closing(sqlite3.connect(home/hs.STATE)) as c:
            c.execute("insert into threads(id,rollout_path,created_at,updated_at,source,model_provider,"
                      "cwd,title,sandbox_policy,approval_mode,creator_user_id) "
                      "values(?,?,1,2,'vscode','test','here','sample','test','test','creator')",
                      (self.i,str(home/self.rel)))
            c.commit()
        with closing(sqlite3.connect(home/hs.PAGES)) as c:
            c.execute("insert into thread_turns(thread_id,turn_id,rollout_ordinal,status) "
                      "values(?,'turn',1,'completed')",(self.i,))
            c.commit()
        with closing(sqlite3.connect(home/hs.DESKTOP)) as c:
            mapped = hs.settings(c,"main")[hs.MAPS[0]]
            mapped[self.i] = {"projectKind":"local","projectId":"p"}
            c.execute("insert or replace into settings values('global',?,?)",
                      (hs.MAPS[0],json.dumps(mapped)))
            c.commit()

    def sync(self, target):
        return hs.sync(self.base,self.homes,target)

    def test_alternating_continuation(self):
        self.assertEqual(self.sync("B"),1)
        for n,profile in enumerate("ABABAB"):
            other = self.homes["B" if profile=="A" else "A"]
            home = self.homes[profile]
            (other/self.rel).write_text(str(n))
            with closing(sqlite3.connect(other/hs.PAGES)) as db:
                db.execute("update thread_turns set rollout_ordinal=?",(n,))
                db.commit()
            self.assertEqual(self.sync(profile),1)
            self.assertEqual(self.sync(profile),0)
            self.assertEqual((home/self.rel).read_text(),str(n))
            self.assertEqual((home/"auth.json").read_text(),profile)
            with closing(sqlite3.connect(home/hs.STATE)) as db:
                self.assertEqual(db.execute("select rollout_path,creator_user_id from threads").fetchall(),
                                 [(str(home/self.rel),"creator")])
            with closing(sqlite3.connect(home/hs.PAGES)) as db:
                self.assertEqual(db.execute("select rollout_ordinal from thread_turns").fetchall(),[(n,)])
        hs.undo(self.base,self.homes,"B")
        self.assertEqual((self.homes["B"]/self.rel).read_text(),"4")

    def test_empty_desktop(self):
        for home in self.homes.values():
            with closing(sqlite3.connect(home/hs.DESKTOP)) as c:
                c.execute("DELETE FROM settings")
                c.commit()
        self.assertEqual(self.sync("B"), 1)

    def test_first_project_then_history(self):
        key = str(uuid.uuid4())
        project = dict(id=key, name="Demo", rootPaths=[r"C:\Demo"], createdAt=1, updatedAt=1)
        with closing(sqlite3.connect(self.homes["A"]/hs.DESKTOP)) as c:
            c.execute("UPDATE settings SET value=? WHERE key='local-projects'", (json.dumps({key: project}),))
            c.execute("UPDATE settings SET value=? WHERE key=?", (
                json.dumps({self.i: {"projectKind":"local","projectId":key}}), hs.MAPS[0]))
            c.commit()
        with closing(sqlite3.connect(self.homes["B"]/hs.DESKTOP)) as c:
            c.execute("DELETE FROM settings")
            c.commit()
        with patch.multiple(projects, ROOT=self.base, HOMES=self.homes):
            self.assertEqual(projects.sync("B", launched=False), 1)
        self.assertEqual(self.sync("B"), 1)
        with closing(sqlite3.connect(self.homes["B"]/hs.DESKTOP)) as c:
            self.assertEqual(hs.settings(c, "main")[hs.MAPS[0]][self.i]["projectId"], key)

    def test_first_launch_without_state(self):
        (self.homes["B"]/hs.STATE).unlink()
        self.assertEqual(self.sync("B"), 0)
        self.assertFalse((self.homes["B"]/hs.STATE).exists())

    def test_no_clobber(self):
        self.sync("B")
        for k,home in self.homes.items():
            (home/self.rel).write_text(k)
        with self.assertRaises(hs.Conflict):
            self.sync("A")
        for k,home in self.homes.items():
            self.assertEqual((home/self.rel).read_text(),k)

    def test_new_b_thread(self):
        self.sync("B")
        self.i=str(uuid.uuid4())
        self.rel=Path("sessions")/("rollout-"+self.i+".jsonl")
        self.add("B")
        self.assertEqual(self.sync("A"),1)
        self.assertEqual((self.homes["A"]/self.rel).read_text(),"first")
        self.assertEqual(self.sync("B"),0)

    def test_compressed_and_rollback(self):
        self.sync("B")
        rollout = self.homes["B"]/self.rel
        packed = rollout.with_suffix(".jsonl.zst")
        rollout.rename(packed)
        packed.write_bytes(b"test archive")
        self.assertEqual(self.sync("A"),1)
        dest = self.homes["A"]/self.rel
        self.assertFalse(dest.exists())
        self.assertEqual(dest.with_suffix(".jsonl.zst").read_bytes(), b"test archive")
        hs.undo(self.base,self.homes,"A")
        self.assertEqual(dest.read_text(),"first")

    def test_skip_while_running(self):
        self.assertEqual(hs.sync(self.base,self.homes,"B",{self.i}),0)
        self.assertFalse((self.homes["B"]/self.rel).exists())
        self.assertEqual(self.sync("B"),1)

    def test_rebase_paste(self):
        self.sync("B")
        src,dst=self.homes["A"],self.homes["B"]
        rel=Path("attachments")/str(uuid.uuid4())/"sample.txt"
        (src/rel).parent.mkdir(parents=True)
        (src/rel).write_text("sample")
        (src/hs.PASTES).write_text(json.dumps({"attachmentPaths":[str(src/rel)],
            "pendingRemovalPaths":[], "textExcerptsByPath":{str(src/rel):"example"}}))
        self.sync("B")
        self.assertEqual((dst/rel).read_text(),"sample")
        self.assertEqual(hs.read_json(dst/hs.PASTES)["attachmentPaths"],[str(dst/rel)])
        hs.undo(self.base,self.homes,"B")
        self.assertFalse((dst/rel).exists())

    def test_initial_restore(self):
        self.sync("B")
        hs.undo(self.base,self.homes,"B")
        self.assertFalse((self.homes["B"]/self.rel).exists())
        self.assertFalse((self.homes["B"]/hs.PAGES).exists())
        self.assertEqual(self.sync("B"),1)

    def test_abort(self):
        self.sync("B")
        (self.homes["B"]/self.rel).write_text("next")
        original=hs.install
        def fault(*args):
            original(*args)
            raise OSError()
        with patch.object(hs,"install",fault),self.assertRaises(OSError):
            self.sync("A")
        self.assertEqual((self.homes["A"]/self.rel).read_text(),"first")
        self.assertEqual(self.sync("A"),1)


if __name__ == "__main__":
    unittest.main()
