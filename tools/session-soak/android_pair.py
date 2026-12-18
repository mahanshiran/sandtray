"""Exercise OS lifecycle on the two dedicated Sandtray Android QA devices."""
import argparse
from contextlib import ExitStack
from datetime import datetime, timezone
import json
import logging
from logging.handlers import RotatingFileHandler
import os
from pathlib import Path
import re
import subprocess
import threading
import time

PACKAGE = "com.mahanshiran.sandtray"
ACTIVITY = PACKAGE + "/com.unity3d.player.UnityPlayerActivity"
AVDS = {"therapist": "Sandtray_QA_Therapist", "client": "Sandtray_QA_Client"}


def adb(serial, *args):
    return subprocess.check_output(["adb", "-s", serial, *args], timeout=30)


def devices():
    found = {}
    for serial in re.findall(r"^(emulator-\d+)\s+device\b", subprocess.check_output(
        ["adb", "devices"], text=True
    ), re.MULTILINE):
        name = adb(serial, "emu", "avd", "name").decode().splitlines()[0]
        if name in AVDS.values():
            if name in found:
                raise RuntimeError(f"More than one running copy of {name}")
            found[name] = serial
    if set(found) != set(AVDS.values()):
        raise RuntimeError("Start the Sandtray_QA_Therapist and Sandtray_QA_Client AVDs")
    return {role: found[name] for role, name in AVDS.items()}


def state(serial):
    screen = adb(serial, "shell", "dumpsys", "activity", "activities").decode()
    resumed = re.search(r"topResumedActivity=ActivityRecord\{[^\n]+", screen)
    pid = adb(serial, "shell", f"pidof {PACKAGE} || true").decode().strip()
    return {"foreground": PACKAGE + "/" in resumed[0] if resumed else None, "pid": pid}


def await_state(serial, foreground):
    deadline = time.monotonic() + 30
    while time.monotonic() < deadline:
        observed = state(serial)
        if observed["foreground"] == foreground and (not foreground or observed["pid"]):
            return observed
        time.sleep(0.5)
    raise RuntimeError(f"{serial} did not reach foreground={foreground}")


class AppLog:
    def __init__(self, serial, role, directory):
        package = adb(serial, "shell", "pm", "list", "packages", "-U", PACKAGE).decode()
        uid = re.search(r"uid:(\d+)", package)
        if not uid:
            raise RuntimeError(f"Install Sandtray on {serial} first")
        self.path = directory / (role + ".log")
        self.handler = RotatingFileHandler(self.path, maxBytes=16*1024*1024, backupCount=7)
        self.process = subprocess.Popen(
            ["adb", "-s", serial, "logcat", "-T", "1", "-v", "epoch", "--uid=" + uid[1]],
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace",
        )
        self.thread = threading.Thread(target=self.copy, daemon=True)
        self.thread.start()

    def copy(self):
        for line in self.process.stdout:
            self.handler.emit(logging.LogRecord("sandtray", logging.INFO, "", 0, line.rstrip(), (), None))

    def check(self):
        if self.process.poll() is not None or not self.thread.is_alive():
            raise RuntimeError(f"Log capture stopped for {self.path.name}")

    def close(self):
        self.process.terminate()
        self.process.wait(timeout=10)
        self.thread.join(timeout=5)
        self.handler.close()


def run(args, directory):
    pair = devices()
    with ExitStack() as stack:
        timeline = stack.enter_context((directory / "timeline.jsonl").open("x", buffering=1))
        streams = []
        started = time.monotonic()

        def record(event, **data):
            entry = dict(utc=datetime.now(timezone.utc).isoformat(), elapsed=round(time.monotonic()-started, 2),
                         event=event, **data)
            timeline.write(json.dumps(entry) + "\n")
            print(event, data, flush=True)

        def inspect():
            for stream in streams:
                stream.check()
            return {role: state(serial) for role, serial in pair.items()}

        def capture(role, label):
            data = adb(pair[role], "exec-out", "screencap", "-p")
            if not data.startswith(b"\x89PNG"):
                raise RuntimeError(f"Screenshot failed for {role}")
            (directory / f"{role}-{label}.png").write_bytes(data)

        try:
            for role, serial in pair.items():
                stream = AppLog(serial, role, directory)
                stack.callback(stream.close)
                streams.append(stream)
            if args.observe_seconds:
                record("capture_started", devices=pair)
                deadline = time.monotonic() + args.observe_seconds
                while True:
                    record("observation", states=inspect())
                    remaining = deadline - time.monotonic()
                    if remaining <= 0:
                        break
                    time.sleep(min(15, remaining))
                record("capture_finished")
                return
            for serial in pair.values():
                adb(serial, "shell", "am", "start", "-n", ACTIVITY)
                await_state(serial, True)
            record("started", devices=pair, cycles=args.cycles, background_seconds=args.background_seconds)
            for cycle in range(1, args.cycles + 1):
                for role in ("client", "therapist"):
                    serial = pair[role]
                    peer = "therapist" if role == "client" else "client"
                    adb(serial, "shell", "input", "keyevent", "KEYCODE_HOME")
                    await_state(serial, False)
                    record("background", role=role, cycle=cycle)
                    deadline = time.monotonic() + args.background_seconds
                    while True:
                        observed = inspect()
                        if observed[role]["foreground"] is not False or not observed[peer]["foreground"] or not observed[peer]["pid"]:
                            raise RuntimeError(f"Unexpected foreground state: {observed}")
                        record("heartbeat", states=observed)
                        remaining = deadline-time.monotonic()
                        if remaining <= 0:
                            break
                        time.sleep(min(15, remaining))
                    adb(serial, "shell", "am", "start", "-n", ACTIVITY)
                    record("resumed", role=role, state=await_state(serial, True))
                    capture(role, "resumed")
                    adb(serial, "shell", "am", "force-stop", PACKAGE)
                    if state(serial)["pid"]:
                        raise RuntimeError(f"{role} process survived force-stop")
                    record("stopped", role=role)
                    adb(serial, "shell", "am", "start", "-n", ACTIVITY)
                    record("relaunched", role=role, state=await_state(serial, True))
            # Catch a Unity/native crash or missing log stream after the final cold start.
            time.sleep(10)
            final = inspect()
            if any(not s["foreground"] or not s["pid"] for s in final.values()):
                raise RuntimeError(f"App did not stay open: {final}")
            for role, stream in zip(pair, streams):
                if stream.path.stat().st_size == 0:
                    raise RuntimeError(f"No application log from {role}")
                capture(role, "final")
            record("os_lifecycle_passed", states=final)
        except BaseException as error:
            record("interrupted" if isinstance(error, KeyboardInterrupt) else "failed", reason=str(error))
            for role in pair:
                try:
                    capture(role, "failure")
                except (OSError, RuntimeError, subprocess.SubprocessError):
                    pass
            raise


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--cycles", type=int, default=1)
    parser.add_argument("--background-seconds", type=int, default=60)
    parser.add_argument("--observe-seconds", type=int, help="Collect both logs without sending app inputs")
    parser.add_argument("--output", type=Path, required=True, help="New private run directory")
    args = parser.parse_args()
    if min(args.cycles, args.background_seconds) < 1 or (args.observe_seconds is not None and args.observe_seconds < 1):
        parser.error("durations and cycles must be positive")
    os.umask(0o077)
    args.output.mkdir(parents=True, exist_ok=False)
    run(args, args.output)
