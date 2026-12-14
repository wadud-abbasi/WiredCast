"""Offline tests. No device enumeration, pairing, input or screen content."""
import os
import unittest
from threading import BrokenBarrierError
from types import SimpleNamespace as NS

import multi_usb as m


def fake_worker(key, live, gate, pipe):
    try:
        gate.wait(5)
        pipe.send({"pid": os.getpid(), "key": key, "live": live})
    finally:
        pipe.close()


def unavailable(key, live, gate, pipe):
    if key == "busy":
        gate.abort()
        pipe.send("busy")
    else:
        try:
            gate.wait(3)
            pipe.send("started")
        except BrokenBarrierError:
            pipe.send("cancelled")
    pipe.close()


class MultiUsbTests(unittest.TestCase):
    def test_usb_only_stable_order(self):
        a, b = (NS(serial=x, connection_type="USB") for x in ["a", "b"])
        lan = NS(serial="c", connection_type="Network")
        self.assertEqual(m.targets([b, lan, a]), m.targets([a, b]))
        for rows in [[], [a, lan], [b, b], [a, b, a]]:
            with self.assertRaises(ValueError):
                m.targets(rows)

    def test_no_double_assignment(self):
        with self.assertRaises(ValueError):
            m.pair(["same", "same"])

    def test_primary_selection_is_local(self):
        panel = NS(display_id=3, primary=True, external=False, state="mode-present")
        self.assertEqual(m.primary([panel]), 3)
        for panels in [[], [panel, panel]]:
            with self.assertRaises(ValueError):
                m.primary(panels)

    def test_real_worker_isolation_and_no_video_by_default(self):
        results = m.pair(["first", "second"], run=fake_worker)
        self.assertNotEqual(results[0]["pid"], results[1]["pid"])
        self.assertEqual([r["key"] for r in results], ["first", "second"])
        self.assertFalse(any(r["live"] for r in results))

    def test_peer_failure_cancels_both(self):
        self.assertEqual(m.pair(["ok", "busy"], True, unavailable), ["cancelled", "busy"])

    def test_only_count_overlapping_samples_after_clean_shutdown(self):
        a = dict(state="closed", intervals=[1, 2, 3])
        b = dict(state="closed", intervals=[2, 3, 4])
        self.assertEqual(m.overlap([a, b]), [2, 3])
        self.assertEqual(m.overlap([a, dict(b, intervals=[4, 5])]), [])
        self.assertEqual(m.overlap([a, dict(b, state="sampled")]), [])


if __name__ == "__main__":
    unittest.main()
