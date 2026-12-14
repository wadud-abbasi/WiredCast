"""Offline tests. These never open a device, decoder, socket or preview."""
import asyncio
import contextlib
import io
import unittest
from unittest.mock import patch
import display_probe as p


def row(display, size=(1280, 800), primary=False):
    return p.DisplaySession.from_device("test", dict(displayId=display, primary=primary, external=not primary,
        type={"integrated" if primary else "wireless": {}}, currentMode=dict(size=size, refreshRate=60),
        nativeSize=(1648, 2368), currentOrientation="rot270"))


class ProbeTests(unittest.TestCase):
    def setUp(self):
        self.rows = [row(1, (1640, 2360), True), row(3, (1920, 1080)), row(4, (0, 0))]

    def test_all_commands_default_to_read_only(self):
        for name in p.COMMANDS:
            self.assertFalse(p.parse([name]).live)

    def test_invalid_modes_fail_closed(self):
        with contextlib.redirect_stderr(io.StringIO()):
            for argv in ["probe-device --live", "test-external-display --preview",
                         "list-services --display 2", "test-external-display --live --secondary --display 3",
                         "test-external-display --lan", "test-external-display --l"]:
                with self.assertRaises(SystemExit):
                    p.parse(argv.split())

    def test_no_synthetic_id(self):
        with self.assertRaises(KeyError):
            p.DisplaySession.from_device("test", {})

    def test_placeholder_is_not_an_active_screen(self):
        self.assertEqual(self.rows[2].state, "inactive")
        args = p.parse("test-external-display --live --display 4".split())
        with self.assertRaises(RuntimeError):
            p.targets(args, self.rows)

    def test_feature_text_is_not_desktop_support(self):
        info = p.assess(self.rows, dict(supportedFeaturesDescription=(
            "Virtual external video output stream, Video output stream by display ID")))
        self.assertTrue(info["virtual_output_advertised"] and info["by_id_advertised"])
        self.assertEqual(info["external_modes"], [3])
        self.assertEqual(info["interactive_external_desktop"], "unverified")
        self.assertEqual(info["display_specific_hid"], "unverified")
        self.assertFalse(p.assess(self.rows, dict(supportedFeatures=972))["by_id_advertised"])

    def test_concurrent_does_not_clone_primary(self):
        args = p.parse("test-concurrent-streams --live".split())
        self.assertEqual(p.targets(args, self.rows), [1, None])
        args.display = 1
        with self.assertRaises(RuntimeError):
            p.targets(args, self.rows)
        args.display = 3
        self.assertEqual(p.targets(args, self.rows), [1, 3])

    def test_ambiguous_or_old_modes_remain_unassigned(self):
        source = {"videoVirtualExternalDisplay": {"size": [1280, 800]}}
        active = self.rows[:2] + [row(4)]
        self.assertEqual(p.correlate(self.rows, active, None, source).display_id, 4)
        self.assertIsNone(p.correlate(active, active, None, source))
        self.assertIsNone(p.correlate(self.rows, active + [row(5)], None, source))
        self.assertIsNone(p.correlate(self.rows, active, 3, {"videoFromDisplayID": {"displayID": 1}}))
        self.assertIsNone(active[-1].input_destination)

    def test_stale_and_duplicate_rows_rejected(self):
        class Info:
            async def get_display_info(self):
                return self.response
        info = Info()
        for response in (dict(current=False), dict(displays=[dict(displayId=1)] * 2)):
            info.response = response
            with self.assertRaises(RuntimeError):
                asyncio.run(p.inventory(info, "test"))

    def test_wire_options_remove_display_selector(self):
        import types
        xpc = types.SimpleNamespace(XpcInt64Type=int)
        with patch.dict("sys.modules", {"pymobiledevice3.remote.xpc_message": xpc}):
            options = {"VideoStreamForDisplayID": {"int": 1}, "transport": "test"}
            p.virtual_options(options, "VirtualExternalDisplay")
            self.assertNotIn("VideoStreamForDisplayID", options)
            self.assertEqual(options["VideoStreamDisplayWidth"]["int"], 1280)
            self.assertEqual(options["VideoStreamDisplayHeight"]["int"], 800)
            self.assertEqual(options["CoreDeviceVideoDisplayMode"]["string"], "VirtualExternalDisplay")
            self.assertEqual(options["transport"], "test")

    def test_serial_redaction(self):
        serial = "00000000-0123456789012345"
        self.assertNotIn(serial, p.describe_error(ValueError(serial)))
        self.assertEqual(len(p.fingerprint(serial)), 16)


if __name__ == "__main__":
    unittest.main()
