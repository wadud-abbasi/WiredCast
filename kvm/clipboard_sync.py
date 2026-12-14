"""Opt-in CoreDevice clipboard. Only changes after both baselines are eligible."""
import asyncio
import ctypes
import io
import os
import plistlib
import re
from urllib.parse import unquote, urlsplit
from pathlib import Path
import stat
import struct
import tempfile
import time
import zipfile

LIMIT = 32 * 1024 * 1024
MAX_FILES = 32
TEXT = "public.utf8-plain-text"
ZIP = "public.zip-archive"
TYPES = {
    ".pdf": "com.adobe.pdf", ".zip": ZIP, ".png": "public.png",
    ".jpg": "public.jpeg", ".gif": "com.compuserve.gif", ".heic": "public.heic",
    ".tiff": "public.tiff", ".webp": "org.webmproject.webp", ".mp4": "public.mpeg-4",
    ".mov": "com.apple.quicktime-movie", ".mp3": "public.mp3", ".m4a": "public.mpeg-4-audio",
    ".docx": "org.openxmlformats.wordprocessingml.document",
    ".pptx": "org.openxmlformats.presentationml.presentation",
    ".xlsx": "org.openxmlformats.spreadsheetml.sheet",
    ".doc": "com.microsoft.word.doc", ".xls": "com.microsoft.excel.xls",
    ".ppt": "com.microsoft.powerpoint.ppt", ".csv": "public.comma-separated-values-text",
    ".rtf": "public.rtf", ".epub": "org.idpf.epub-container",
}
EXT = {v: k for k, v in TYPES.items()}
EXT.update({"com.pkware.zip-archive": ".zip", "public.data": ".bin", "public.content": ".bin"})
TYPES.update({".jpeg": "public.jpeg", ".jfif": "public.jpeg", ".tif": "public.tiff"})
PLAIN = (TEXT, "public.plain-text", "public.text", "public.url")
IMAGES = (".png", ".jpg", ".gif", ".heic", ".tiff", ".webp")
FILE_TYPES = ("com.apple.DocumentManager.FINode.File", "com.apple.DocumentManager.FPItem.File", "public.file-url")
MAX_PIXELS = 24_000_000


class Skip(Exception):
    """Short user-facing reason, never include clipboard data or paths."""


def check_size(size):
    if size > LIMIT:
        raise Skip("skipped · exceeds 32 MiB")


def item(uti, raw):
    check_size(len(raw))
    return {"types": [uti], "data": {uti: {"data": raw}}}


def picture(raw, fmt):
    """Convert between a Windows packed DIB and a standard encoded picture."""
    from PIL import Image
    with Image.open(io.BytesIO(raw), formats=("DIB", "BMP", "PNG", "JPEG", "TIFF", "WEBP", "GIF")) as src:
        if src.width * src.height > MAX_PIXELS:
            raise Skip("skipped · image larger than 24 MP")
        out = io.BytesIO()
        if fmt == "DIB":
            src.convert("RGB").save(out, "BMP")
            return out.getvalue()[14:]  # CF_DIB omits the BMP file header.
        src.convert("RGBA").save(out, "PNG", compress_level=2)
        return out.getvalue()


def image_formats(files):
    """Advertise the file even when Windows has no decoder for its image type."""
    if len(files) != 1 or files[0][0] not in IMAGES:
        return None
    ext, raw = files[0]
    try:
        dib = picture(raw, "DIB")
        png = raw if ext == ".png" else picture(raw, "PNG")
        return png, dib
    except (OSError, ValueError, Skip):
        return None


def read_files(paths, dropping=False):
    if not 1 <= len(paths) <= MAX_FILES:
        raise Skip("skipped · select 1–32 files")
    files = []
    total = 0
    for path in map(Path, paths):
        if (not path.is_absolute() or path.drive.startswith("\\") or ":" in str(path)[2:]
                or path.resolve().drive.startswith("\\")):
            raise Skip("skipped · local files only")
        if dropping and path.resolve().is_relative_to(cache_folder().resolve()):
            raise Skip("These files already came from the device.")
        info = path.lstat()
        if not stat.S_ISREG(info.st_mode) or getattr(info, "st_file_attributes", 0) & 0x400:
            raise Skip("skipped · choose regular files")
        check_size(total + info.st_size)
        with path.open("rb") as stream:
            data = stream.read(LIMIT - total + 1)
        total += len(data)
        check_size(total)
        files.append((path, data))
    return files


def file_items(files):
    """Expose each recognized file as its own attachment, on both copy and drop."""
    known = []
    other = []
    known_bytes = 0
    for path, data in files:
        uti = TYPES.get(path.suffix.lower())
        if uti and data:
            known.append(item(uti, data))
            known_bytes += len(data)
        else:
            other.append((path, data))
    if not other:
        return known
    # Preserve unknown names and empty files without hiding PDFs or images in a ZIP.
    buf = io.BytesIO()
    used = set()
    with zipfile.ZipFile(buf, "w") as archive:
        for path, data in other:
            name = path.name
            n = 1
            while name.casefold() in used:
                n += 1
                name = f"{path.stem} ({n}){path.suffix}"
            used.add(name.casefold())
            archive.writestr(name, data)
    check_size(buf.tell() + known_bytes)
    return known + [item(ZIP, buf.getvalue())]


def decode(snapshot):
    items = snapshot["pasteboard"]["items"]
    if not 1 <= len(items) <= MAX_FILES:
        raise Skip("skipped · empty or too many items")
    files = []
    total = 0
    for entry in items:
        # Only use inline bytes. Never follow device paths, URLs or file promises.
        data = entry.get("data", {})
        types = entry["types"]
        file_copy = any(t in FILE_TYPES for t in types)
        # A Files item commonly starts with an opaque FINode, then the real file.
        # Prefer specific content over generic data or a file reference.
        candidates = [t for t in types if t in EXT and EXT[t] != ".bin"]
        if not file_copy and len(items) == 1:
            # Prefer a Windows-decodable image when Photos offers both HEIC and JPEG.
            candidates.sort(key=lambda t: EXT[t] == ".heic")
            candidates = [t for t in PLAIN if t in types] + candidates
        else:
            candidates.extend(t for t in types if t in PLAIN and t != "public.url")
        candidates.extend(t for t in types if EXT.get(t) == ".bin")
        for uti in candidates:
            raw = data.get(uti, {}).get("data")
            if not isinstance(raw, bytes):
                if data.get(uti, {}).get("size", 0) > LIMIT:
                    raise Skip("skipped · exceeds 32 MiB")
                continue
            total += len(raw)
            check_size(total)
            if uti in PLAIN:
                if file_copy or len(items) > 1:
                    files.append((".txt", raw))
                    break
                text = raw.decode("utf-8-sig")
                if text.strip("\ufffc \t\r\n") and "\0" not in text and not text.lower().startswith("file:"):
                    return text
            if uti in EXT:
                files.append((EXT[uti], raw))
                break
        else:
            raise Skip("skipped · app did not supply supported data")
    return files


def source_name(entry, ext, index):
    """Use only a leaf name with the extension selected by the decoded UTI."""
    fallback = f"Device-{index}{ext}"
    name = ""
    for uti in FILE_TYPES:
        raw = entry.get("data", {}).get(uti, {}).get("data")
        if not isinstance(raw, bytes) or len(raw) > 1024 * 1024:
            continue
        try:
            if uti == "public.file-url":
                values = [raw.decode("utf-8")]
            else:
                values = plistlib.loads(raw, fmt=plistlib.FMT_BINARY)["$objects"]
            for obj in values:
                if isinstance(obj, dict) and "_filename" in obj:
                    ref = obj["_filename"]
                    candidate = values[ref.data] if isinstance(ref, plistlib.UID) else ref
                    if isinstance(candidate, str):
                        name = candidate
                        break
                if isinstance(obj, str) and obj.startswith("file://"):
                    name = unquote(urlsplit(obj).path.rsplit("/", 1)[-1])
            if name:
                break
        except (ValueError, IndexError, KeyError, TypeError, OverflowError, RecursionError):
            continue
    if not name or re.search(r'[<>:"/\\|?*\x00-\x1f\u202a-\u202e\u2066-\u2069]', name):
        return fallback
    stem = Path(name).stem.strip(" .")[:95].rstrip(" .")
    if not stem or Path(stem + ext).is_reserved():
        return fallback
    return stem + ext


def unique_name(name, taken):
    path = Path(name)
    candidate = name
    index = 1
    while candidate.casefold() in taken:
        index += 1
        candidate = f"{path.stem} ({index}){path.suffix}"
    taken.add(candidate.casefold())
    return candidate


async def destinations(rsd):
    from pymobiledevice3.services.installation_proxy import InstallationProxyService
    async with InstallationProxyService(rsd) as apps:
        items = await apps.browse(options={"ApplicationType": "User"}, attributes=[
            "CFBundleIdentifier", "CFBundleDisplayName", "CFBundleName",
            "UIFileSharingEnabled", "LSSupportsOpeningDocumentsInPlace"])
    return {a["CFBundleIdentifier"]: a.get("CFBundleDisplayName") or a.get("CFBundleName") or a["CFBundleIdentifier"]
            for a in items if a.get("UIFileSharingEnabled") and a.get("LSSupportsOpeningDocumentsInPlace")
            and a.get("CFBundleIdentifier")}


async def save_documents(rsd, bundle, documents):
    """Write only in the selected app's shared folder, without replacing an existing file."""
    import uuid
    from pymobiledevice3.services.house_arrest import HouseArrestService
    apps = await destinations(rsd)
    if bundle not in apps:
        raise Skip("Select an available Files app in KVM.")
    host = await HouseArrestService.create(rsd, bundle, documents_only=True)
    folder = "/Documents/WiredCast"
    try:
        if not await host.exists(folder):
            await host.makedirs(folder)
        if not await host.isdir(folder):
            raise Skip("Cannot open the WiredCast folder.")
        used = {n.casefold() for n in await host.listdir(folder)}
        for path, raw in documents:
            if not unlocked():
                raise Skip("Windows locked during transfer.")
            tmp = folder + "/.upload-" + uuid.uuid4().hex
            try:
                await host.set_file_contents(tmp, raw)
                name = unique_name(path.name, used)
                target = folder + "/" + name
                if await host.exists(target):
                    raise Skip("Name conflict. Try again.")
                await host.rename(tmp, target)
            except BaseException:
                from contextlib import suppress
                with suppress(Exception):
                    await host.rm_single(tmp)
                raise
        return apps[bundle]
    finally:
        await host.close()


MEDIA = set(IMAGES) | {".jpeg", ".jfif", ".tif", ".mov", ".mp4"}


async def deliver_drop(rsd, pb, paths, bundle, paste, sync, paste_documents=False, paste_media=True):
    files = await asyncio.to_thread(read_files, paths, True)
    items = await asyncio.to_thread(file_items, files)
    docs = [(path, data) for path, data in files if path.suffix.lower() not in MEDIA]
    saved = None
    if not unlocked():
        raise Skip("Unlock Windows and drop again.")
    if docs and bundle:
        try:
            saved = await save_documents(rsd, bundle, docs)
        except Exception:
            raise Skip("Folder save incomplete. Check Files and the selected app.")
    if not unlocked():
        raise Skip("Windows locked during transfer.")
    try:
        sync.remote = revision(await pb.set(items))
    except Exception:
        if saved:
            raise Skip("Saved in Files. Clipboard unavailable.")
        raise
    prefix = "Saved in " + saved + " / WiredCast. " if saved else ""
    # An ordinary copy never types into the focused app. Mixed drops require
    # consent for both categories. Avoid pasting a newer, unrelated clipboard.
    allowed = (not docs or paste_documents) and (len(docs) == len(files) or paste_media)
    if allowed and paste and unlocked():
        current = await asyncio.wait_for(pb.get(data_policy={"allPromised": {}}), 4)
        if revision(current) != sync.remote:
            return prefix + "Clipboard changed. Drop again."
        try:
            if unlocked() and await paste():
                return prefix + "Paste requested. Check the draft before sending."
        except Exception:
            return prefix + "Check the draft. Paste manually if needed."
    return prefix + "Copied to device. Use Paste in the destination app."


async def pull(pb, metadata):
    """Fetch promised contents for Files and images, avoiding slow rich-text pulls."""
    entries = metadata["pasteboard"]["items"]
    if not 1 <= len(entries) <= MAX_FILES:
        raise Skip("skipped · empty or too many items")
    resolve = False
    for entry in entries:
        types = entry["types"]
        if not types:
            continue
        primary = types[0]
        secondary = any(t in EXT or t in PLAIN for t in types[1:])
        if secondary and (primary not in PLAIN or any(t in FILE_TYPES for t in types)):
            resolve = True
    if resolve:
        from pymobiledevice3.remote.core_device.pasteboard_service import policy_threshold
        policy = policy_threshold(LIMIT + 1)
    else:
        policy = {"promiseSecondary": {}}
    return await asyncio.wait_for(pb.get(data_policy=policy), 60)


def buffer_replies(connection):
    """Assemble fragmented RemoteXPC replies on a dedicated bulk data channel.

    The pinned transport reparses and copies every prefix as frames arrive.
    Keep its HTTP/2 flow control and its typed XPC decoder.
    """
    from pymobiledevice3.remote.xpc_message import (
        XpcWrapperHeader, XpcWrapper, XpcMessageType, decode_xpc_object)
    pending = bytearray()
    async def receive():
        while True:
            while len(pending) < XpcWrapperHeader.SIZE:
                pending.extend((await connection._receive_next_data_frame()).data)
            size = XpcWrapperHeader.SIZE + XpcWrapperHeader.parse(pending).size
            if size > 3 * LIMIT + 1048576:
                raise ValueError("File transfer reply too large")
            while len(pending) < size:
                pending.extend((await connection._receive_next_data_frame()).data)
            packet = bytes(memoryview(pending)[:size])
            del pending[:size]
            obj = XpcWrapper.parse(packet).payload
            if obj is None:
                continue
            if obj.type != XpcMessageType.DICTIONARY:
                raise ValueError("Invalid file transfer reply")
            if obj.data:
                return decode_xpc_object(obj)
    connection.receive_response = receive


def unlocked():
    user = ctypes.WinDLL("user32", use_last_error=True)
    user.OpenInputDesktop.restype = ctypes.c_void_p
    desktop = user.OpenInputDesktop(0, False, 0x100)
    if not desktop:
        return False
    user.CloseDesktop(ctypes.c_void_p(desktop))
    return True


def cache_folder():
    return Path(os.environ["LOCALAPPDATA"]) / "WiredCast" / "kvm" / "Clipboard"


def prune():
    # Remove only generated files. Do not unpack archives or follow links.
    root = cache_folder()
    if not root.is_dir():
        return
    for folder in root.glob("copy-*"):
        if folder.is_symlink() or folder.is_junction() or not folder.is_dir():
            continue
        if time.time() - folder.stat().st_mtime < 86400:
            continue
        for path in folder.iterdir():
            if path.is_file() and not path.is_symlink() and (path.suffix in EXT.values() or path.suffix == ".txt"):
                path.unlink(missing_ok=True)
        if not any(folder.iterdir()):
            folder.rmdir()


class Windows:
    incoming_names = None
    def __init__(self):
        import win32clipboard as wc
        self.wc = wc
        self.png = wc.RegisterClipboardFormat("PNG")
        self.origin = wc.RegisterClipboardFormat("WiredCast.KVM.Files" + os.environ.get("WIREDCAST_KVM_SUFFIX", ""))
        self.sequence = wc.GetClipboardSequenceNumber
        self.private = [wc.RegisterClipboardFormat(name) for name in
                        ("ExcludeClipboardContentFromMonitorProcessing", "Clipboard Viewer Ignore",
                         "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard")]

    def open(self):
        for attempt in range(6):
            try:
                self.wc.OpenClipboard()
                return
            except self.wc.error:
                if attempt == 5:
                    raise Skip("skipped · clipboard busy")
                time.sleep(.04)

    def has_files(self):
        return self.wc.IsClipboardFormatAvailable(15)

    def read(self, expected):
        wc = self.wc
        image = None
        self.open()
        try:
            if self.sequence() != expected:
                return None
            for fmt in self.private:
                if wc.IsClipboardFormatAvailable(fmt):
                    if fmt in self.private[:2] or not any(wc.GetClipboardData(fmt)):
                        raise Skip("skipped · private copy")
            if self.has_files():
                paths = wc.GetClipboardData(15)
            elif wc.IsClipboardFormatAvailable(self.png):
                image = wc.GetClipboardData(self.png)
            elif wc.IsClipboardFormatAvailable(8):
                image = wc.GetClipboardData(8)
            elif wc.IsClipboardFormatAvailable(13):
                text = wc.GetClipboardData(13)
                return item(TEXT, text.encode("utf-8")) if text else None
            else:
                raise Skip("skipped · unsupported Windows format")
        finally:
            wc.CloseClipboard()
        if image is not None:
            if not image.startswith(b"\x89PNG\r\n\x1a\n"):
                image = picture(image, "PNG")
            return item("public.png", image)
        return file_items(read_files(paths))

    def write(self, value, expected):
        wc = self.wc
        if isinstance(value, list):
            formats = image_formats(value)
            root = cache_folder()
            root.mkdir(parents=True, exist_ok=True)
            folder = Path(tempfile.mkdtemp(prefix="copy-", dir=root))
            paths = []
            taken = set()
            for index, (ext, raw) in enumerate(value, 1):
                name = self.incoming_names[index-1] if self.incoming_names else f"Device-{index}{ext}"
                path = folder / unique_name(name, taken)
                with path.open("xb") as stream:
                    stream.write(raw)
                paths.append(str(path))
            # DROPFILES header and a double-NUL-terminated list of UTF-16 paths.
            drop = struct.pack("<IiiII", 20, 0, 0, 0, 1) + ("\0".join(paths) + "\0\0").encode("utf-16le")
        self.open()
        try:
            if self.sequence() != expected or not unlocked():
                return None
            wc.EmptyClipboard()
            wc.SetClipboardData(self.private[0], bytes(4))
            if isinstance(value, list):
                if formats:
                    png, dib = formats
                    wc.SetClipboardData(self.png, png)
                    wc.SetClipboardData(8, dib)
                # Publish the marker before CF_HDROP, which can cause shell
                # clipboard listeners to immediately request the file list.
                wc.SetClipboardData(self.origin, bytes(4))
                wc.SetClipboardData(15, drop)
            else:
                wc.SetClipboardText(value, 13)
        finally:
            wc.CloseClipboard()
        # Windows can add synthesized text formats when the clipboard closes.
        return self.sequence()


def revision(snapshot):
    meta = snapshot["pasteboard"]["metadata"]
    return meta.get("nonce"), meta["changeCount"]


class Sync:
    status = "connecting"
    local = remote = None
    pending = result = paste = None
    windows = None
    blocked_copy = None

    def __init__(self):
        self.drop_ready = asyncio.Event()

    async def ready_to_paste(self):
        """Wait briefly for file uploads so Command+V cannot paste the previous item."""
        win = self.windows
        if win is None or self.local is None:
            return True
        seq = win.sequence()
        if seq == self.blocked_copy:
            return False
        if seq == self.local or not win.has_files():
            return True
        # Stay well inside the input worker's deadline. Never replay keys later
        # when focus could be on another app or conversation.
        for _ in range(20):
            await asyncio.sleep(.02)
            if seq != win.sequence() or seq == self.blocked_copy or not unlocked():
                return False
            if self.local == seq:
                return True
        self.status = "file transfer pending · paste again when ready"
        return False

    def queue_drop(self, job):
        if self.pending is not None or self.result is not None or self.remote is None:
            return False
        self.pending = job
        self.drop_ready.set()
        return True

    async def run(self, rsd):
        from pymobiledevice3.remote.core_device.pasteboard_service import PasteboardService
        from contextlib import suppress
        win = Windows()
        self.rsd = rsd
        with suppress(OSError):
            await asyncio.to_thread(prune)
        while True:
            try:
                async with PasteboardService(rsd) as pb:
                    buffer_replies(pb.service)
                    await self.connected(win, pb)
            except Exception:
                self.status = "unavailable · retrying"
                await asyncio.sleep(4)

    async def connected(self, win, pb):
        self.windows = win
        async def current():
            return await asyncio.wait_for(pb.get(data_policy={"allPromised": {}}), 4)

        # Baseline once per unlocked control session. Reopening just the pasteboard
        # channel must not discard copies made while it was temporarily unavailable.
        if self.remote is None:
            self.remote = revision(await current())
            self.local = win.sequence()
        self.status = "on · text, images and files"
        while True:
            # A deliberate file drop can start immediately. Keep idle clipboard
            # traffic at the existing polling rate on both Apple routes.
            try:
                await asyncio.wait_for(self.drop_ready.wait(), .10)
            except TimeoutError:
                pass
            self.drop_ready.clear()
            if not unlocked():
                if self.pending is not None:
                    self.pending = None
                    self.result = "Drop cancelled while locked."
                self.status = "paused"
                while not unlocked():
                    await asyncio.sleep(.5)
                self.remote, self.local = revision(await current()), win.sequence()
                self.status = "on · text, images and files"
                continue
            if self.pending is not None:
                job, self.pending = self.pending, None
                self.status = "sending dropped files"
                try:
                    # Let the ordinary copy watcher resume on the next *new* change.
                    self.local = win.sequence()
                    async with asyncio.timeout(90):
                        self.result = await deliver_drop(self.rsd, pb, job["paths"], job["bundle"],
                                                         self.paste, self, job.get("pasteDocuments", False),
                                                         job["paste"])
                except Skip as exc:
                    self.result = str(exc)
                except Exception:
                    self.result = "Transfer interrupted. Check the device before retrying."
                    raise
                self.status = self.result
                continue
            seq = win.sequence()
            if seq != self.local:
                try:
                    outgoing = await asyncio.to_thread(win.read, seq)
                except Skip as exc:
                    self.status = str(exc)
                    self.blocked_copy = seq if win.has_files() else None
                    self.local = seq
                    continue
                except (OSError, UnicodeError, win.wc.error):
                    self.status = "skipped · cannot access Windows copy"
                    self.blocked_copy = seq if win.has_files() else None
                    self.local = seq
                    continue
                if outgoing and seq == win.sequence() and unlocked():
                    self.status = "sending"
                    items = outgoing if isinstance(outgoing, list) else [outgoing]
                    result = await asyncio.wait_for(pb.set(items), 60)
                    self.remote = revision(result)
                    self.blocked_copy = None
                    self.status = "files ready to paste" if isinstance(outgoing, list) else "sent to device"
                elif not unlocked():
                    self.blocked_copy = seq
                self.local = seq
                continue
            metadata = await current()
            change = revision(metadata)
            if change == self.remote or seq != win.sequence():
                continue
            self.status = "receiving"
            try:
                snapshot = await pull(pb, metadata)
                if revision(snapshot) != change or seq != win.sequence():
                    continue
                try:
                    value = decode(snapshot)
                    if isinstance(value, list):
                        win.incoming_names = [source_name(entry, ext, i) for i, (entry, (ext, _)) in
                                              enumerate(zip(snapshot["pasteboard"]["items"], value), 1)]
                    written = await asyncio.to_thread(win.write, value, seq)
                except (OSError, UnicodeError, win.wc.error):
                    raise Skip("skipped · cannot write Windows copy")
                if written is None:
                    continue
                self.local = written
                self.status = "received from device"
            except Skip as exc:
                self.status = str(exc)
            self.remote = change
