"""Offline integration tests for the standalone collector; no systemd or proxy required."""
import json
import runpy
import socket
import tempfile
import threading
import unittest
from datetime import datetime
from pathlib import Path
from unittest.mock import patch
from zoneinfo import ZoneInfo

sampler = runpy.run_path(Path(__file__).resolve().parents[3] / "deploy/systemd/mistyberry-ladder-stats")
accumulate = sampler["accumulate"]
zone = ZoneInfo("Asia/Shanghai")


def millis(local):
    return int(datetime.fromisoformat(local).replace(tzinfo=zone).timestamp() * 1000)


def sample(download, upload, core="a"):
    return {"generation": core, "download": download, "upload": upload}


class RateHistoryTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.live = Path(directory.name) / "run" / "rates.json"
        self.disk = Path(directory.name) / "state" / "rates.json"
        self.live.parent.mkdir()
        self.disk.parent.mkdir()
        self.now = millis("2026-12-31T23:59:56")
        self.history = sampler["RateHistory"](self.live, self.disk)

    def record(self, elapsed, reading, wall=None):
        return self.history.record(reading, self.now + (elapsed if wall is None else wall), elapsed)

    def test_real_elapsed_units_tail_and_checkpoint_recovery(self):
        self.assertEqual(self.record(0, sample(10, 20)), [])
        self.assertEqual(self.record(1250, sample(135, 270)), [[self.now + 1250, 100, 200]])
        self.record(2250, None)
        self.assertEqual(self.record(3250, sample(235, 570))[-1], [self.now + 3250, 50, 150])
        for i in range(1, 12):
            tail = self.record(3250 + i * 1000, sample(235 + i, 570 + i * 2))
        self.assertEqual(len(tail), 8)
        self.assertEqual(tail, json.loads(self.live.read_bytes())[-8:])
        self.assertEqual(json.loads(self.disk.read_bytes()), [])
        self.record(60_000, None)
        saved = json.loads(self.disk.read_bytes())
        self.assertEqual(saved, self.history.points)
        self.record(61_000, sample(500, 700))
        self.record(62_000, sample(500, 700))
        latest = self.history.points
        self.assertEqual(latest[-1], [self.now + 62_000, 0, 0])
        self.assertEqual(sampler["RateHistory"](self.live, self.disk).points, latest)
        self.assertEqual(json.loads(self.disk.read_bytes()), saved)
        self.history.save()
        self.live.unlink()
        self.history = sampler["RateHistory"](self.live, self.disk)
        self.assertEqual(self.history.points, latest)
        self.record(63_000, sample(999999, 999999))
        self.assertEqual(self.history.points, latest)

    def test_generation_reset_long_gap_and_clock_discontinuity_do_not_spike(self):
        self.record(0, sample(10, 10))
        self.record(1000, sample(9, 300))
        self.record(2000, sample(400, 300, "b"))
        self.record(4501, sample(900_000, 700, "b"))
        self.record(5501, sample(900_100, 900, "b"), wall=4551)
        self.record(6501, sample(900_200, 950, "b"), wall=4000)
        self.record(7501, sample(900_300, 999, "b"), wall=4000)
        self.record(8501, sample(900_400, 1500, "b"), wall=10100)
        self.record(9501, sample(2**62, 1700, "b"), wall=11100)
        self.assertEqual(self.history.points, [])
        self.record(10501, sample(2**62 + 10, 1720, "b"), wall=12100)
        self.assertEqual(self.history.points, [[self.now + 12100, 10, 20]])
        self.record(11501, None, wall=100)
        self.assertEqual(self.history.points, [])

    def test_one_hour_window_is_bounded_and_expires_even_if_core_is_offline(self):
        points = [[self.now - 3_600_000 + i * 1000, 5, 10] for i in range(3601)]
        sampler["publish"](self.live, points, False)
        self.history = sampler["RateHistory"](self.live, self.disk)
        self.record(0, sample(0, 0))
        self.assertEqual(len(self.history.points), 3601)
        self.record(1000, sample(20, 10))
        self.record(1900, sample(29, 19))
        self.assertEqual(len(self.history.points), 3601)
        self.assertEqual(self.history.points[-1], [self.now + 1900, 10, 10])
        self.assertTrue(all(x[0] < y[0] for x, y in zip(self.history.points, self.history.points[1:])))
        self.record(3_601_900, None)
        self.assertEqual(len(self.history.points), 1)
        self.record(3_601_901, None)
        self.history.save()
        for path in (self.live, self.disk):
            self.assertEqual(json.loads(path.read_bytes()), [])

    def test_corrupt_history_cannot_poison_recovery_or_accounting(self):
        valid = [[self.now, 8, 9]]
        sampler["publish"](self.disk, valid, True)
        totals = self.live.with_name("totals.json")
        checkpoint = self.disk.with_name("totals.json")
        legacy = accumulate(None, sample(20, 10), self.now, zone)
        sampler["publish"](checkpoint, legacy, True)
        for malformed in (b"{", b"[] " + b" " * (224 * 1024), b"{}", b"[[1,0]]", b"[[1,0,0],[1,0,0]]",
                          b"[[2,0,0],[1,0,0]]", b"[[1,2,true]]", b"[[1,-1,0]]", b"[[1,0,2.5]]",
                          b"[[1,0,9007199254740992]]", json.dumps([[x, 1, 2] for x in range(1, 3603)]).encode()):
            self.live.write_bytes(malformed)
            self.assertEqual(sampler["restore_rates"](self.live, self.disk), valid)
        self.disk.write_text("bad")
        self.assertEqual(sampler["restore_rates"](self.live, self.disk), [])
        totals.write_text("broken")
        self.assertEqual(sampler["restore_totals"](totals, checkpoint), legacy)
        sampler["publish"](totals, {**legacy, "rates": "broken"}, False)
        checkpoint.unlink()
        self.assertEqual(sampler["restore_totals"](totals, checkpoint), legacy)

    def test_history_write_failure_isolated_and_retried(self):
        self.record(0, sample(0, 0))
        with patch.dict(self.history.record.__globals__, publish=unavailable):
            self.assertEqual(self.record(1000, sample(5, 2)), [[self.now + 1000, 5, 2]])
            self.history.save()
        self.record(2000, None)
        self.history.save()
        self.assertEqual(json.loads(self.live.read_bytes()), self.history.points)
        self.assertEqual(json.loads(self.disk.read_bytes()), self.history.points)

    def test_daemon_live_tail_is_compact_and_exit_checkpoints_both_files(self):
        readings = iter([sample(10 + n, 20 + n * 2) for n in range(12)])
        ticks = iter(self.now + n * 1000 for n in range(12))
        stamps = iter(n * 1000 for n in range(12))
        stopped = unittest.mock.Mock()
        stopped.wait.side_effect = [False] * 11 + [True]
        with (patch.dict(sampler["main"].__globals__, clash_counters=lambda: next(readings)),
              patch.dict("os.environ", RUNTIME_DIRECTORY=str(self.live.parent), STATE_DIRECTORY=str(self.disk.parent)),
              patch("threading.Event", return_value=stopped), patch("signal.signal"),
              patch("time.time_ns", side_effect=lambda: next(ticks) * 1_000_000),
              patch("time.monotonic_ns", side_effect=lambda: next(stamps) * 1_000_000)):
            sampler["main"]()
        history = json.loads(self.live.read_bytes())
        self.assertEqual(len(history), 11)
        self.assertEqual(history, json.loads(self.disk.read_bytes()))
        live = self.live.with_name("totals.json").read_bytes()
        self.assertLessEqual(len(live), 4096)
        summary = json.loads(live)
        self.assertEqual(summary.pop("rates"), history[-8:])
        self.assertEqual(summary["total"], {"download": 11, "upload": 22})
        self.assertEqual(summary, json.loads(self.disk.with_name("totals.json").read_bytes()))


def unavailable(*args):
    raise OSError("simulated storage failure")


class TrafficSamplerTests(unittest.TestCase):
    def test_calendar_boundaries_and_missing_sample(self):
        state = accumulate(None, sample(600, 800), millis("2026-12-30T23:59:55"), zone)
        self.assertEqual(state["total"], {"download": 0, "upload": 0})
        state = accumulate(state, sample(700, 810), millis("2026-12-31T00:00:05"), zone)
        self.assertEqual(state["day"], {"download": 50, "upload": 5})
        self.assertEqual(state["month"], {"download": 100, "upload": 10})
        state = accumulate(state, sample(900, 830), millis("2026-12-31T23:59:59"), zone)
        state = accumulate(state, None, millis("2027-01-01T00:00:00"), zone)
        self.assertEqual(state["month"]["download"], 0)
        self.assertEqual(state["total"]["download"], 300)
        state = accumulate(state, sample(940, 850), millis("2027-01-01T00:00:01"), zone)
        self.assertEqual(state["day"], {"download": 20, "upload": 10})
        self.assertEqual(state["month"], state["day"])
        self.assertEqual(state["total"], {"download": 340, "upload": 50})

    def test_process_switch_reset_and_durable_resume(self):
        state = accumulate(None, sample(30, 70), 1000, zone)
        state = accumulate(state, sample(80, 200), 2000, zone)
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "totals.json"
            sampler["publish"](path, state, True)
            state = json.loads(path.read_bytes())
            state = accumulate(state, sample(80, 200), 3000, zone)
            self.assertEqual(state["total"], {"download": 50, "upload": 130})
            state = accumulate(state, sample(4, 300), 4000, zone)
            self.assertEqual(state["total"], {"download": 54, "upload": 230})
            state = accumulate(state, sample(400, 500, "b"), 5000, zone)
            self.assertEqual(state["total"], {"download": 454, "upload": 730})
            sampler["publish"](path, state, True)
            self.assertEqual(json.loads(path.read_bytes()), state)

    def test_adapter_reconnects_without_retaining_connections(self):
        with tempfile.TemporaryDirectory() as directory:
            path = str(Path(directory) / "control.sock")
            for n in (200, 5):
                with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as server:
                    server.bind(path)
                    server.listen(1)
                    response = json.dumps({"downloadTotal": n, "uploadTotal": 7, "connections": [{"id": "private"}]}).encode()

                    def reply():
                        client, _ = server.accept()
                        with client:
                            client.recv(4096)
                            client.sendall(b"HTTP/1.1 200 OK\r\nConnection: close\r\n\r\n" + response)

                    thread = threading.Thread(target=reply)
                    thread.start()
                    reading = sampler["clash_counters"](path)
                    thread.join()
                    self.assertEqual(reading["download"], n)
                    self.assertEqual(reading["upload"], 7)
                    self.assertNotIn("connections", reading)
                Path(path).unlink()

    def test_usage_ledger_persists_node_and_app_totals_without_pruning_or_double_counting(self):
        with tempfile.TemporaryDirectory() as directory:
            live = Path(directory) / "run" / "usage.json"
            disk = Path(directory) / "state" / "usage.json"
            live.parent.mkdir()
            disk.parent.mkdir()
            ledger = sampler["UsageLedger"](live, disk)
            # Initial install captures active connection counters and sets baseline.
            ledger.record(
                sample(500, 200, "core-1"),
                [
                    ("c1", "node-a", "/usr/bin/codex", 300, 120),
                    ("c2", "node-b", "/usr/bin/firefox", 200, 80),
                ],
                1000,
                0,
            )
            self.assertEqual(ledger.nodes["node-a"], {"download": 300, "upload": 120})
            self.assertEqual(ledger.nodes["node-b"], {"download": 200, "upload": 80})
            self.assertEqual(ledger.apps["/usr/bin/codex"], {"download": 300, "upload": 120})
            # Next tick: c1 grows, c2 closes, c3 opens. Closed c2 / node-b / firefox are never pruned.
            ledger.record(
                sample(900, 350, "core-1"),
                [
                    ("c1", "node-a", "/usr/bin/codex", 550, 200),
                    ("c3", "DIRECT", "", 150, 70),
                ],
                2000,
                1000,
            )
            self.assertEqual(ledger.nodes["node-a"], {"download": 550, "upload": 200})
            self.assertEqual(ledger.nodes["node-b"], {"download": 200, "upload": 80})
            self.assertEqual(ledger.nodes["DIRECT"], {"download": 150, "upload": 70})
            self.assertEqual(ledger.apps["/usr/bin/firefox"], {"download": 200, "upload": 80})
            self.assertEqual(ledger.apps[""], {"download": 150, "upload": 70})
            ledger.save()

            # Collector restart within same core-1 restores active offsets and avoids double-counting c1.
            restarted = sampler["UsageLedger"](live, disk, "core-1")
            restarted.record(
                sample(1000, 380, "core-1"),
                [("c1", "node-a", "/usr/bin/codex", 650, 230)],
                3000,
                2000,
            )
            self.assertEqual(restarted.nodes["node-a"], {"download": 650, "upload": 230})
            self.assertEqual(restarted.nodes["node-b"], {"download": 200, "upload": 80})

            # Proxy core restart (core-2) resets connection counters to zero; historical records continue adding.
            restarted.record(
                sample(40, 10, "core-2"),
                [("c9", "node-b", "/usr/bin/firefox", 40, 10)],
                4000,
                3000,
            )
            self.assertEqual(restarted.nodes["node-b"], {"download": 240, "upload": 90})
            self.assertEqual(restarted.apps["/usr/bin/firefox"], {"download": 240, "upload": 90})
            restarted.save()
            saved = json.loads(disk.read_bytes())
            self.assertEqual(saved["nodes"]["node-a"], {"download": 650, "upload": 230})
            self.assertEqual(saved["nodes"]["node-b"], {"download": 240, "upload": 90})
            self.assertEqual(saved["apps"]["/usr/bin/codex"], {"download": 650, "upload": 230})
            self.assertEqual(saved["apps"]["/usr/bin/firefox"], {"download": 240, "upload": 90})

            # Unclean crash where active.json was lost while core-2 stayed alive does not double-count c9.
            live.with_name("active.json").unlink()
            disk.with_name("active.json").unlink()
            recovered = sampler["UsageLedger"](live, disk, "core-2")
            recovered.record(
                sample(40, 10, "core-2"),
                [("c9", "node-b", "/usr/bin/firefox", 40, 10)],
                5000,
                4000,
            )
            self.assertEqual(recovered.nodes["node-b"], {"download": 240, "upload": 90})
            recovered.record(
                sample(90, 25, "core-2"),
                [("c9", "node-b", "/usr/bin/firefox", 90, 25)],
                6000,
                5000,
            )
            self.assertEqual(recovered.nodes["node-b"], {"download": 290, "upload": 105})


if __name__ == "__main__":
    unittest.main()
