import asyncio
import struct
import unittest
from types import SimpleNamespace
import bridge
import clipboard_sync as clip
import io
from pathlib import Path
import tempfile
from unittest.mock import patch
import zipfile
from importlib.util import find_spec


class ClipboardTests(unittest.IsolatedAsyncioTestCase):
    def test_incoming_file_marks_shelf_before_file_list(self):
        from unittest.mock import Mock
        win = object.__new__(clip.Windows)
        win.wc = Mock()
        win.private = [101]
        win.origin = 102
        win.sequence = lambda: 22
        with tempfile.TemporaryDirectory() as tmp, patch.object(clip, "cache_folder", return_value=Path(tmp)), \
                patch.object(clip, "unlocked", return_value=True):
            win.write([(".docx", b"sample")], 22)
            writes = [call.args for call in win.wc.SetClipboardData.call_args_list]
            self.assertEqual([fmt for fmt, _ in writes], [101, 102, 15])
            self.assertEqual(writes[1][1], bytes(4))
            path = writes[-1][1][20:].decode("utf-16le").rstrip("\0")
            self.assertEqual(Path(path).read_bytes(), b"sample")
            win.wc.CloseClipboard.assert_called_once()

    def test_drop_names(self):
        import plistlib
        for value, expected in [("lab notes.pdf", "lab notes.pdf"), ("CON.pdf","Device-1.pdf"),
                                ("../unsafe.pdf","Device-1.pdf"), ("name.exe","name.pdf")]:
            archive = plistlib.dumps({"$objects": [{"_filename": plistlib.UID(1)}, value]},
                                      fmt=plistlib.FMT_BINARY)
            self.assertEqual(clip.source_name(clip.item(clip.FILE_TYPES[1], archive), ".pdf", 1), expected)
        uri = b"file:///private/test/Report%20Final.pdf"
        self.assertEqual(clip.source_name(clip.item("public.file-url", uri), ".pdf", 1), "Report Final.pdf")
        self.assertEqual(clip.unique_name("Report.pdf", {"report.pdf", "report (2).pdf"}), "Report (3).pdf")

    async def test_drops_honor_file_type_and_destination(self):
        from unittest.mock import AsyncMock
        response = {"pasteboard": {"metadata": {"changeCount": 21}}}
        pb = SimpleNamespace(set=AsyncMock(return_value=response), get=AsyncMock(return_value=response))
        sync = clip.Sync()
        paste = AsyncMock(return_value=True)
        with tempfile.TemporaryDirectory() as tmp, patch.object(clip,"unlocked",return_value=True), \
                patch.object(clip,"save_documents",new_callable=AsyncMock,return_value="Example") as save:
            photo = Path(tmp)/"test.png"
            doc = Path(tmp)/"notes.pdf"
            photo.write_bytes(b"PNG")
            doc.write_bytes(b"PDF")
            await clip.deliver_drop(None,pb,[photo],"app",paste,sync)
            paste.assert_awaited_once()
            save.assert_not_awaited()
            self.assertEqual(sync.remote, (None,21))
            paste.reset_mock()
            result = await clip.deliver_drop(None,pb,[photo,doc],"app",paste,sync)
            self.assertIn("Example", result)
            paste.assert_not_awaited()
            save.assert_awaited_once_with(None,"app",[(doc,b"PDF")])
            self.assertEqual(len(pb.set.call_args.args[0]),2)
            result = await clip.deliver_drop(None,pb,[doc],"",paste,sync)
            self.assertIn("Use Paste",result)
            self.assertEqual(save.await_count,1)
            paste.assert_not_awaited()
            result = await clip.deliver_drop(None, pb, [doc], "", paste, sync,
                                             paste_documents=True, paste_media=False)
            self.assertIn("Check the draft", result)
            paste.assert_awaited_once()
            self.assertEqual(pb.set.call_args.args[0], [clip.item("com.adobe.pdf", b"PDF")])
            paste.reset_mock()
            await clip.deliver_drop(None, pb, [doc, photo], "", paste, sync, True, False)
            paste.assert_not_awaited()
            await clip.deliver_drop(None, pb, [doc, photo], "app", paste, sync, True, True)
            paste.assert_awaited_once()
            paste.reset_mock()
            pb.get.return_value = {"pasteboard": {"metadata": {"changeCount": 22}}}
            result = await clip.deliver_drop(None, pb, [doc], "", paste, sync, True)
            self.assertIn("Clipboard changed", result)
            paste.assert_not_awaited()
            with patch.object(clip,"cache_folder",return_value=Path(tmp)), self.assertRaises(clip.Skip):
                await clip.deliver_drop(None,pb,[photo],"",paste,sync)

    async def test_paste_releases_and_respects_held_keys(self):
        from unittest.mock import AsyncMock
        hid = SimpleNamespace(send_keyboard=AsyncMock())
        link = bridge.Apple(hid)
        link.ids[1] = 7
        link.keys = [225]
        self.assertFalse(await link.paste_attachments())
        hid.send_keyboard.assert_not_awaited()
        link.keys = []
        self.assertTrue(await link.paste_attachments())
        self.assertEqual([x.args for x in hid.send_keyboard.call_args_list],
                         [(7, [227]), (7, [227, 25]), (7, [227]), (7, [])])

    @patch.object(clip, "unlocked", return_value=True)
    async def test_quick_paste_waits_for_new_file_and_never_replays(self, unlocked):
        from unittest.mock import AsyncMock
        sync = clip.Sync()
        sync.windows = SimpleNamespace(sequence=lambda: 12, has_files=lambda: True)
        sync.local = 11
        hid = SimpleNamespace(send_keyboard=AsyncMock())
        link = bridge.Apple(hid)
        link.ids[1] = 7
        link.ready_to_paste = sync.ready_to_paste
        chord = bytes([8, 0, 25, 0, 0, 0, 0, 0])
        asyncio.get_running_loop().call_later(.05, setattr, sync, "local", 12)
        await link.send(1, chord)
        self.assertEqual(link.keys, [227, 25])
        await link.send(1, bytes(8))
        sync.local = 11
        await link.send(1, chord)
        self.assertEqual(link.keys, [227])
        sync.local = 12
        await link.send(1, chord)
        self.assertEqual(link.keys, [227])
        await link.send(1, bytes(8))
        await link.send(1, chord)
        self.assertEqual(link.keys, [227, 25])
        await link.send(1, bytes(8))
        sync.local = 11
        sync.windows.has_files = lambda: False
        self.assertTrue(await sync.ready_to_paste())

    async def test_explorer_copy_to_pasteboard_keeps_individual_attachments(self):
        from unittest.mock import Mock
        win = object.__new__(clip.Windows)
        win.private = []
        win.wc = Mock()
        win.wc.IsClipboardFormatAvailable.side_effect = lambda fmt: fmt == 15
        win.sequence = lambda: 12
        sync = clip.Sync()
        sync.local = 11
        sync.remote = (None, 4)
        delivered = asyncio.Event()
        async def send(items):
            self.assertEqual(items, [clip.item("com.adobe.pdf", b"pdf"),
                                     clip.item(clip.TYPES[".docx"], b"word")])
            delivered.set()
            return {"pasteboard": {"metadata": {"changeCount": 5}}}
        with tempfile.TemporaryDirectory() as tmp, patch.object(clip, "unlocked", return_value=True):
            pdf, word = Path(tmp) / "report.pdf", Path(tmp) / "notes.docx"
            pdf.write_bytes(b"pdf")
            word.write_bytes(b"word")
            win.wc.GetClipboardData.return_value = [str(pdf), str(word)]
            task = asyncio.create_task(sync.connected(win, SimpleNamespace(set=send)))
            try:
                await asyncio.wait_for(delivered.wait(), 2)
                self.assertEqual(sync.local, 12)
                self.assertEqual(sync.remote, (None, 5))
                self.assertEqual(sync.status, "files ready to paste")
            finally:
                task.cancel()
                await asyncio.gather(task, return_exceptions=True)

    @unittest.skipUnless(find_spec("pymobiledevice3"), "requires Apple transport")
    async def test_buffered_frames(self):
        from pymobiledevice3.remote.xpc_message import create_xpc_wrapper
        raw = b"x" * 310000
        packet = create_xpc_wrapper({"image": raw}, message_id=1)
        remaining = iter([packet[:8], packet[8:28], packet[28:] + packet])
        async def receive():
            return SimpleNamespace(data=next(remaining))
        channel = SimpleNamespace(_receive_next_data_frame=receive)
        clip.buffer_replies(channel)
        for _ in range(2):
            self.assertEqual((await channel.receive_response())["image"], raw)

    async def test_drop_wakes_only_ready_session(self):
        sync, idle = clip.Sync(), clip.Sync()
        self.assertFalse(sync.queue_drop({"paths": []}))
        self.assertFalse(sync.drop_ready.is_set())
        sync.remote = (None, 5)
        self.assertTrue(sync.queue_drop({"paths": ["sample"]}))
        self.assertTrue(sync.drop_ready.is_set())
        self.assertFalse(sync.queue_drop({"paths": ["second"]}))
        self.assertFalse(idle.drop_ready.is_set())

    async def test_reopen_does_not_skip_pending_copy(self):
        sync = clip.Sync()
        sync.remote, sync.local = (None, 1), 10
        async def get(data_policy):
            return {"pasteboard": {"metadata": {"changeCount": 2}, "items": [clip.item(clip.TEXT, b"new")]}}
        def write(value, seq):
            self.assertEqual((value, seq), ("new", 10))
            return 11
        win = SimpleNamespace(sequence=lambda: 10, write=write, wc=SimpleNamespace(error=RuntimeError))
        with patch.object(clip, "unlocked", return_value=True):
            task = asyncio.create_task(sync.connected(win, SimpleNamespace(get=get)))
            try:
                async with asyncio.timeout(2):
                    while sync.local != 11:
                        await asyncio.sleep(.01)
                self.assertEqual(sync.remote, (None, 2))
            finally:
                task.cancel()
                with self.assertRaises(asyncio.CancelledError):
                    await task

    @unittest.skipUnless(find_spec("pymobiledevice3"), "requires Apple transport")
    async def test_files_secondary_representation(self):
        marker = "com.apple.DocumentManager.FINode.File"
        doc = clip.TYPES[".docx"]
        metadata = {"pasteboard": {"items": [{"types": [marker, doc]}]}}
        async def get(data_policy):
            self.assertEqual(data_policy["thresholdData"]["bytes"], clip.LIMIT + 1)
            return {"pasteboard": {"items": [{"types": [marker, doc], "data": {
                marker: {"data": b"opaque"}, doc: {"data": b"document"}}}]}}
        result = await clip.pull(SimpleNamespace(get=get), metadata)
        self.assertEqual(clip.decode(result), [(".docx", b"document")])
        result["pasteboard"]["items"][0]["data"][doc] = {"isPromised": True, "size": clip.LIMIT + 1}
        with self.assertRaisesRegex(clip.Skip, "exceeds"):
            clip.decode(result)

    async def test_fast_text_with_rich_secondary(self):
        entry = clip.item(clip.TEXT, b"Notes text")
        entry["types"].append("public.rtf")
        metadata = {"pasteboard": {"items": [entry]}}
        async def get(data_policy):
            self.assertEqual(data_policy, {"promiseSecondary": {}})
            return metadata
        self.assertEqual(clip.decode(await clip.pull(SimpleNamespace(get=get), metadata)), "Notes text")

    @unittest.skipUnless(find_spec("PIL"), "requires Apple transport image support")
    def test_image_formats(self):
        dib = struct.pack("<IiiHHIIiiII", 40, 4, 2, 1, 24, 0, 24, 0, 0, 0, 0) + bytes(range(24))
        png = clip.picture(dib, "PNG")
        self.assertTrue(png.startswith(b"\x89PNG"))
        self.assertEqual(clip.image_formats([(".png", png)])[1][40:], dib[40:])
        self.assertIsNone(clip.image_formats([(".png", b"bad data")]))
        self.assertIsNone(clip.image_formats([(".png", png), (".png", png)]))
        self.assertIsNone(clip.image_formats([(".pdf", b"pdf")]))

    def test_files(self):
        with tempfile.TemporaryDirectory() as tmp:
            a = Path(tmp) / "file.pdf"
            a.write_bytes(b"%PDF-test")
            pdf, = clip.file_items(clip.read_files([a]))
            self.assertEqual(clip.decode({"pasteboard": {"items": [pdf]}}), [(".pdf", a.read_bytes())])
            word = Path(tmp) / "sample.DOCX"
            word.write_bytes(b"word")
            pic = Path(tmp) / "sample.JPEG"
            pic.write_bytes(b"jpeg")
            items = clip.file_items(clip.read_files([a, word, pic]))
            self.assertEqual([i["types"][0] for i in items],
                             ["com.adobe.pdf", "org.openxmlformats.wordprocessingml.document", "public.jpeg"])
            self.assertEqual(clip.decode({"pasteboard": {"items": items}}),
                             [(".pdf", b"%PDF-test"), (".docx", b"word"), (".jpg", b"jpeg")])
            b = Path(tmp) / "private.dat"
            b.write_bytes(b"\x00\xff")
            first, packed = clip.file_items(clip.read_files([a, b, b]))
            self.assertEqual(first, pdf)
            with zipfile.ZipFile(io.BytesIO(packed["data"][clip.ZIP]["data"])) as z:
                self.assertEqual(z.namelist(), ["private.dat", "private (2).dat"])
                self.assertEqual(z.read("private.dat"), b.read_bytes())
            with self.assertRaises(clip.Skip):
                clip.read_files([tmp])
            with patch.object(clip, "LIMIT", 4), self.assertRaises(clip.Skip):
                clip.read_files([a])
            with patch.object(clip,"LIMIT",len(packed["data"][clip.ZIP]["data"])), self.assertRaises(clip.Skip):
                clip.file_items(clip.read_files([a, b, b]))

    def test_reject_references_and_promises(self):
        for data in (clip.item("public.file-url", b"file:///private/file"),
                     clip.item("public.url", b"file:///private/file"),
                     {"types": ["public.png"], "data": {"public.png": {"isPromised": True}}}):
            with self.assertRaises(clip.Skip):
                clip.decode({"pasteboard": {"items": [data]}})

    async def test_changes_only_and_no_echo(self):
        state = SimpleNamespace(local=1, remote=9, reads=0, writes=0, sets=0)
        def snapshot():
            return {"pasteboard": {"metadata": {"changeCount": state.remote},
                                   "items": [clip.item(clip.TEXT, "iPad ✓".encode())]}}
        async def get(data_policy):
            return snapshot()
        async def send(items):
            self.assertEqual(items, [clip.item(clip.TEXT, b"PC")])
            state.sets += 1
            state.remote += 1
            return snapshot()
        def read(seq):
            state.reads += 1
            return clip.item(clip.TEXT, b"PC")
        def write(value, seq):
            self.assertEqual(value, "iPad ✓")
            state.writes += 1
            state.local += 1
            return state.local
        win = SimpleNamespace(sequence=lambda: state.local, read=read, write=write, wc=SimpleNamespace(error=RuntimeError))
        pb = SimpleNamespace(get=get, set=send)
        with patch.object(clip, "unlocked", return_value=True):
            task = asyncio.create_task(clip.Sync().connected(win, pb))
            try:
                await asyncio.sleep(.35)
                self.assertEqual((state.reads, state.writes), (0, 0))
                state.local += 1
                await asyncio.sleep(.55)
                self.assertEqual((state.sets, state.writes), (1, 0))
                state.remote += 1
                await asyncio.sleep(.55)
                self.assertEqual((state.reads, state.writes, state.sets), (1, 1, 1))
            finally:
                task.cancel()
                with self.assertRaises(asyncio.CancelledError):
                    await task


class WireTests(unittest.IsolatedAsyncioTestCase):
    async def test_auto_prefers_only_selected_usb(self):
        args = SimpleNamespace(auto=True, lan=False, device="chosen", command="test-link")
        with patch.object(bridge, "usb_targets", return_value={"other", "chosen"}):
            await bridge.choose_route(args)
            self.assertFalse(args.lan)
        with patch.object(bridge, "usb_targets", return_value={"other"}):
            await bridge.choose_route(args)
            self.assertTrue(args.lan)
        for forced in (True, False):
            args.auto = False
            args.lan = forced
            await bridge.choose_route(args)
            self.assertEqual(args.lan, forced)
        args.auto = True
        args.device = ""
        with self.assertRaises(bridge.Blocked):
            await bridge.choose_route(args)

    async def test_cable_handoff_ignores_another_ipad(self):
        with patch.object(bridge.asyncio, "sleep", return_value=None), \
                patch.object(bridge, "usb_targets", side_effect=[{"other"}, {"chosen"}]) as scan:
            with self.assertRaisesRegex(bridge.Blocked, "USB-C attached"):
                await bridge.watch_usb("chosen")
            self.assertEqual(scan.await_count, 2)

    def test_bonjour_txt(self):
        data = b'\x0cidentifier=a\x09authTag=b\x06junk=c'
        self.assertEqual(bridge._txt_pairs(data), {'identifier':'a', 'authTag':'b'})
        self.assertEqual(bridge._txt_pairs(data[:-1]), {})

    async def test_paired_lan_uses_verified_endpoints_only(self):
        from unittest.mock import patch
        seen = []
        async def connect(identifier, host, port, autopair, connect_timeout):
            self.assertFalse(autopair)
            seen.append((identifier, host, port))
            if len(seen) == 1:
                raise OSError()
            return 'connected'
        service = SimpleNamespace(create_core_device_tunnel_service_using_remotepairing=connect)
        with patch.object(bridge, 'bonjour_peers', return_value=[('192.0.2.1', 1234), ('fe80::1%15', 1234)]):
            self.assertEqual(await bridge.paired_peer(service, 'peer'), 'connected')
        self.assertEqual(seen, [('peer','192.0.2.1',1234), ('peer','fe80::1%15',1234)])

    def test_absolute_coordinates_and_buttons(self):
        for mask in (0, 1, 2, 4, 5):
            raw = bridge.pointer(12345, 65535, mask)
            self.assertEqual(len(raw), 19)
            self.assertEqual(struct.unpack('<BiiBBQ', raw)[:5], (19, 12345, 65535, mask, 0))

    def test_keyboard(self):
        self.assertEqual(bridge.usages(bytes([10, 0, 4, 5, 0, 0, 0, 0])), [225, 227, 4, 5])
        self.assertEqual(bridge.usages(bytes(8)), [])

    def test_one_step_one_report(self):
        for d in (-12, 12):
            reports = list(bridge.wheel_packets(0, d))
            self.assertEqual(len(reports), 1)
            self.assertEqual(struct.unpack('<BBBbbiiQ', reports[0])[:5], (7, 0, 0, 0, d*3))

    def test_high_resolution_wheel(self):
        small = list(bridge.wheel_packets(1, -1))*12
        big = list(bridge.wheel_packets(12, -12))
        for packets in (small, big):
            fields = [struct.unpack('<BBBbbiiQ', p) for p in packets]
            self.assertEqual(sum(f[3] for f in fields), 36)
            self.assertEqual(sum(f[4] for f in fields), -36)

    def test_multi_notch_and_reversal(self):
        packets = [p for d in (-127, 127) for p in bridge.wheel_packets(0, d)]
        values = [struct.unpack('<BBBbbiiQ', p)[4] for p in packets]
        self.assertEqual(values, [-127]*3 + [127]*3)
        self.assertEqual(list(bridge.wheel_packets(0, 0)), [])

    async def test_lock_and_rotation(self):
        state = {'primary': True, 'currentOrientation': 'rot270', 'nativeSize': [1640, 2360]}

        async def info():
            return {'displays': [state]}

        async def locked(_):
            return locked.flag

        locked.flag = 0
        client = bridge.Apple(None)
        client.info = SimpleNamespace(get_display_info=info)
        client.notifications = SimpleNamespace(notify_get_state=locked)
        await client.check_display()
        self.assertEqual(client.size, (2360, 1640))
        client.ids = {1: 101, 2: 102}
        client.last = (1, 2, 0)
        for angle, size in [('rot0', (1640, 2360)), ('rot180', (1640, 2360)),
                            ('rot90', (2360, 1640)), ('rot270', (2360, 1640))]:
            state['currentOrientation'] = angle
            await client.check_display()
            self.assertEqual(client.size, size)
            self.assertIsNone(client.last)
            self.assertEqual(client.ids, {1: 101, 2: 102})
        locked.flag = 1
        with self.assertRaisesRegex(bridge.Blocked, 'Unlock'):
            await client.check_display()


if __name__ == '__main__':
    unittest.main()
