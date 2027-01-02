"""Exercise the privileged switch with a temporary state directory and fake worker."""
import json
import runpy
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock


class GeoUpdateTests(unittest.TestCase):
    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        root = Path(work.name)
        path = Path(__file__).resolve().parents[3] / "deploy/systemd/mistyberry-ladder-geo-update"
        self.update = runpy.run_path(str(path))["update"]
        self.config = root / "config.json"
        self.version = root / "version"
        self.pending = root / "pending"
        self.active = Mock(return_value=True)
        self.restart = Mock()
        self.old = {"tag": "202612280100", "ip": "a" * 64, "site": "b" * 64}
        self.new = {"tag": "202612290100", "ip": "c" * 64, "site": "d" * 64}
        self.line = "19 " + " ".join(self.new.values())
        self.worker = Mock(side_effect=[self.line, "updated"])
        self.update.__globals__.update(ROOT=root, CONFIG=self.config, VERSION=self.version,
                                      JOURNAL=root / "geo-previous.json", active=self.active,
                                      restart=self.restart, worker=self.worker)
        self.before = {"mistyberry-ladder-geo": self.old, "rules": ["MATCH,Auto"], "tun": {"enable": True}}
        self.config.write_text(json.dumps(self.before))
        self.version.write_text("19\n")

    def test_only_geo_changes(self):
        self.assertEqual("updated", self.update())
        after = json.loads(self.config.read_bytes())
        self.assertEqual(after, {**self.before, "mistyberry-ladder-geo": self.new})
        self.assertEqual(self.version.read_text(), "20\n")
        self.restart.assert_called_once()
        self.assertEqual(self.worker.call_args.args[0], "--geo-commit")

    def test_unpublished_edits_keep_their_own_version(self):
        self.worker.side_effect = [self.line.replace("19 ", "22 "), "updated"]
        self.assertEqual("updated", self.update())
        self.assertEqual(self.version.read_text(), "19\n")
        self.assertEqual(self.worker.call_args.args[1], 22)
        self.assertEqual(json.loads(self.config.read_bytes()), {**self.before, "mistyberry-ladder-geo": self.new})

    def test_restart_or_commit_failure_restores_confirmed_state(self):
        for restart_error in (True, False):
            self.worker.side_effect = [self.line, "deferred"]
            self.restart.reset_mock()
            self.restart.side_effect = [RuntimeError(), None] if restart_error else [None, None]
            self.assertEqual("failed", self.update())
            self.assertEqual(json.loads(self.config.read_bytes()), self.before)
            self.assertEqual(self.version.read_text(), "19\n")
            self.assertEqual(self.restart.call_count, 2)

    def test_old_invalid_disabled_and_unconfirmed_are_skipped(self):
        for result in ("disabled", "deferred", "current"):
            self.worker.side_effect = [result]
            self.assertEqual(result, self.update())
        for invalid in (self.line + " --extra", "19 " + " ".join(self.old.values()), "../bad"):
            self.worker.side_effect = [invalid]
            with self.assertRaises(ValueError):
                self.update()
        self.pending.touch()
        self.assertEqual("deferred", self.update())
        self.pending.unlink()
        self.active.return_value = False
        self.assertEqual("deferred", self.update())
        self.restart.assert_not_called()

    def test_interactive_change_during_download_wins(self):
        def change(*_):
            self.version.write_text("24\n")
            return self.line
        self.worker.side_effect = change
        self.assertEqual("deferred", self.update())
        self.assertEqual(self.version.read_text(), "24\n")
        self.restart.assert_not_called()
