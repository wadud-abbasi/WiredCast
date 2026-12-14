"""Exercise the bundled AirPlay H.264 decode-to-preview pipeline on Windows."""
import argparse
import ctypes as c
import os
from pathlib import Path
import subprocess
import tempfile


def test_pipeline(runtime, require_gpu, temp, width=320, height=240, rotate=False):
    binary = runtime / "bin"
    with os.add_dll_directory(str(binary)):
        os.environ["PATH"] = str(binary) + os.pathsep + os.environ["PATH"]
        os.environ["GST_PLUGIN_SYSTEM_PATH_1_0"] = str(runtime / "lib/gstreamer-1.0")
        os.environ["GST_PLUGIN_PATH_1_0"] = ""
        os.environ["GST_REGISTRY"] = str(temp / "registry.bin")
        gst = c.CDLL(str(binary / "libgstreamer-1.0-0.dll"))

        def api(name, result, *args):
            function = getattr(gst, name)
            function.restype = result
            function.argtypes = args
            return function

        ptr = c.c_void_p
        api("gst_init", None, ptr, ptr)(None, None)
        factory = api("gst_element_factory_find", ptr, c.c_char_p)
        parse = api("gst_parse_launch", ptr, c.c_char_p, c.POINTER(ptr))
        set_state = api("gst_element_set_state", c.c_int, ptr, c.c_int)
        get_bus = api("gst_element_get_bus", ptr, ptr)
        wait = api("gst_bus_timed_pop_filtered", ptr, ptr, c.c_uint64, c.c_uint)
        unref = api("gst_object_unref", None, ptr)
        source = temp / "source.h264"
        segments = [(width, height)]
        if rotate:
            # Exercise a changing frame length, plus a pure width/height swap.
            segments = [(752, 1080), (1554, 1080), (1080, 1554), (752, 1080)]
            tools = Path(os.environ["LOCALAPPDATA"]) / "WiredCast/Packages/toolchain/msys64/ucrt64/bin"
            env = dict(os.environ, PATH=str(tools) + os.pathsep + os.environ["PATH"])
            flags = subprocess.check_output([tools / "pkg-config.exe", "--cflags", "--libs", "gstreamer-1.0"],
                                            text=True, env=env).split()
            harness = temp / "track.c"
            harness.write_text('#include "WiredCastY4m.h"\n'
                               '__declspec(dllexport) void track(GstElement *p) { wiredcast_track_format(p); }\n')
            library = temp / "track.dll"
            subprocess.run([tools / "gcc.exe", "-shared", "-O2", "-I", Path(__file__).resolve().parents[1] / "scripts",
                            harness, "-o", library, *flags], check=True, env=env)
            probe = c.CDLL(str(library))
            track = probe.track
            track.restype = None
            track.argtypes = [ptr]
        with source.open("wb") as stream:
            for w, h in segments:
                subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i",
                                f"testsrc2=size={w}x{h}:rate=12", "-frames:v", "12",
                                "-c:v", "libx264", "-pix_fmt", "yuv420p", "-f", "h264", "-"],
                               stdout=stream, check=True)
        decoders = ["avdec_h264", "decodebin"]
        hardware = factory(b"d3d11h264dec")
        if hardware:
            unref(hardware)
            decoders.append("d3d11h264dec")
        elif require_gpu:
            raise RuntimeError("The runtime did not find a Direct3D 11 H.264 decoder.")
        for decoder in decoders:
            target = temp / (decoder + ".y4m")
            graph = (f'filesrc location="{source.as_posix()}" ! h264parse ! {decoder} ! '
                     f'videoconvert ! video/x-raw,format=I420 ! y4menc ! filesink location="{target.as_posix()}"')
            error = ptr()
            pipeline = parse(graph.encode(), c.byref(error))
            if error or not pipeline:
                raise RuntimeError(f"Could not construct the {decoder} pipeline.")
            if rotate:
                track(pipeline)
            bus = get_bus(pipeline)
            try:
                if set_state(pipeline, 4) == 0:  # GST_STATE_PLAYING
                    raise RuntimeError(f"Could not start {decoder}.")
                eos = wait(bus, 10_000_000_000, 1)  # GST_MESSAGE_EOS
                if not eos:
                    raise RuntimeError(f"{decoder} did not reach the end of the clip.")
                api("gst_message_unref", None, ptr)(eos)
            finally:
                set_state(pipeline, 1)  # GST_STATE_NULL flushes the file sink
                unref(bus)
                unref(pipeline)
            with target.open("rb") as output:
                for w, h in segments:
                    header = output.readline(4096).split()
                    if not {b"YUV4MPEG2", f"W{w}".encode(), f"H{h}".encode()}.issubset(header):
                        raise RuntimeError(f"Missing {w}x{h} format change from {decoder}.")
                    frame_bytes = w * h * 3 // 2
                    for frame in range(12):
                        if output.readline(4096).strip() != b"FRAME" or len(output.read(frame_bytes)) != frame_bytes:
                            raise RuntimeError(f"Missing frame {frame+1} from {decoder}.")
                if output.read(1):
                    raise RuntimeError(f"Unexpected extra data from {decoder}.")
            print(f"{decoder} {segments}: {12*len(segments)} frames verified")


        if rotate:
            import _ctypes
            _ctypes.FreeLibrary(probe._handle)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runtime", type=Path, help="AirPlay directory inside the build or installation")
    parser.add_argument("--rotate", action="store_true", help="Exercise the UxPlay format probe with live size changes")
    parser.add_argument("--require-gpu", action="store_true")
    parser.add_argument("--size", type=int, nargs=2, metavar=("WIDTH", "HEIGHT"), default=(320, 240))
    args = parser.parse_args()
    if any(n <= 0 or n % 2 for n in args.size) or max(args.size) > 1920 or min(args.size) > 1080:
        parser.error("Use positive even dimensions up to 1920 by 1080 in either orientation.")
    with tempfile.TemporaryDirectory() as tmp:
        test_pipeline(args.runtime.resolve(), args.require_gpu, Path(tmp), *args.size, args.rotate)
