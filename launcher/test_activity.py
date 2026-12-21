import os
import json
from pathlib import Path
import sqlite3
import tempfile
import unittest
from contextlib import closing

from activity import active


class ActivityTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.home = Path(folder.name)
        self.history = "thread_history_1.sqlite"
        self.execute(self.history, "CREATE TABLE thread_turns(started_at,status,completed_at)")
        self.execute("queue_1.sqlite", "CREATE TABLE queued_items(id)")

    def execute(self, file, sql):
        with closing(sqlite3.connect(self.home/file)) as db:
            db.execute(sql)
            db.commit()

    def test_turns(self):
        self.execute(self.history, "INSERT INTO thread_turns VALUES(50,'inProgress',NULL)")
        self.assertFalse(active(self.home, 100))
        self.execute(self.history, "INSERT INTO thread_turns VALUES(120,'inProgress',NULL)")
        self.assertTrue(active(self.home, 100))
        self.execute(self.history, "UPDATE thread_turns SET status='completed',completed_at=130")
        self.assertFalse(active(self.home, 100))

    def test_waiting(self):
        self.execute("queue_1.sqlite", "INSERT INTO queued_items VALUES(1)")
        self.assertTrue(active(self.home, 100))

    def test_background_process(self):
        path = self.home / "process_manager/chat_processes.json"
        path.parent.mkdir()
        path.write_text(json.dumps([{"osPid":os.getpid(), "startedAtMs":120000}]))
        self.assertTrue(active(self.home, 100))

    def test_empty_profile_and_unrecognized_history(self):
        (self.home/self.history).unlink()
        self.execute("state_5.sqlite", "CREATE TABLE threads(id)")
        self.assertFalse(active(self.home, 100))
        self.execute("state_5.sqlite", "INSERT INTO threads VALUES(1)")
        with self.assertRaises(ValueError):
            active(self.home, 100)


if __name__ == "__main__":
    unittest.main()
