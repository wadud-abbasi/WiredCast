"""Follow newly rendered frames from an active WiredCast connection for 15 minutes."""
import argparse
import os
from pathlib import Path
import re
import time


def monitor(path, seconds, max_gap):
    start = time.monotonic()
    last_seen = start
    first = previous = session = None
    longest = 0
    next_report = start + 60
    pattern = re.compile(r"\[session=([^\]]+)\].*d3d_preview render=(\d+) ")
    with path.open(encoding="utf-8", errors="replace") as stream:
        stream.seek(0, 2)
        while True:
            now = time.monotonic()
            for line in stream:
                match = pattern.search(line)
                if not match:
                    continue
                count = int(match[2])
                if previous is not None and (match[1] != session or count < previous):
                    raise RuntimeError("The renderer session or frame counter restarted.")
                if count != previous:
                    longest = max(longest, now-last_seen)
                    last_seen = now
                    if first is None:
                        first = count
                    previous, session = count, match[1]
            if now-last_seen > max_gap:
                raise RuntimeError(f"No newly advancing preview counter for {max_gap} seconds.")
            if now >= next_report or now-start >= seconds:
                print(f"{now-start:.0f}s: counter {previous}, longest interval {longest:.1f}s", flush=True)
                next_report = now + 60
            if now-start >= seconds:
                if first is None or previous <= first:
                    raise RuntimeError("No sustained preview observed.")
                print(f"PASS: {previous-first} additional rendered frames in observed counter range.")
                return
            time.sleep(0.25)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--minutes", type=float, default=15)
    parser.add_argument("--max-gap", type=float, default=35)
    args = parser.parse_args()
    if args.minutes <= 0 or args.max_gap <= 0:
        parser.error("duration and maximum gap must be positive")
    monitor(Path(os.environ["LOCALAPPDATA"], "WiredCast/Logs/capture.log"), args.minutes*60, args.max_gap)
