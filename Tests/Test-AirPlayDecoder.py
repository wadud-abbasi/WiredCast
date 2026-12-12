"""Exercise the bundled AirPlay H.264 decode-to-preview pipeline on Windows."""
import argparse
import ctypes as c
import os
from pathlib import Path
import subprocess
import tempfile


def test_pipeline(runtime, require_gpu, temp):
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
        subprocess.run(["ffmpeg", "-v", "error", "-f", "lavfi", "-i",
                        "testsrc2=size=320x240:rate=12", "-frames:v", "12",
                        "-c:v", "libx264", "-pix_fmt", "yuv420p", "-f", "h264", str(source)], check=True)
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
                header = output.readline().split()
                if not {b"YUV4MPEG2", b"W320", b"H240"}.issubset(header):
                    raise RuntimeError(f"Invalid frame header from {decoder}.")
                for frame in range(12):
                    if output.readline().strip() != b"FRAME" or len(output.read(320*240*3//2)) != 115200:
                        raise RuntimeError(f"Missing frame {frame+1} from {decoder}.")
                if output.read(1):
                    raise RuntimeError(f"Unexpected extra data from {decoder}.")
            print(f"{decoder}: 12/12 frames")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("runtime", type=Path, help="AirPlay directory inside the build or installation")
    parser.add_argument("--require-gpu", action="store_true")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        test_pipeline(args.runtime.resolve(), args.require_gpu, Path(tmp))
