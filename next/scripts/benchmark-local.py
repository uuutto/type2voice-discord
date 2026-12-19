"""Measure the native worker request/response boundary without playback or result caching.

Use the voice-studio interpreter, or pass --studio to a regular Python. All timings
include IPC and decoding of the float32 PCM. Optional reports contain only
fixed test sentences, metadata and PCM hashes, no speech or reference files.
"""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path
import statistics
import subprocess
import sys
from time import perf_counter

WORKER = Path(__file__).resolve().parents[1] / "src/Type2Voice.Studio/local/voxcpm_worker.py"
CASES = [
    ("short", "收到", "自动", False, 1),
    ("chat", "可以可以", "自动", False, 1),
    ("medium", "等我一下，我马上就到。", "自动", False, 1),
    ("long", "你们先往前走，我在这边看着，等我到了再一起出发。", "自动", False, 1),
    ("emotion", "你们太坑了！", "自动", False, 1),
    ("quality", "等我一下，我马上就到。", "自动", True, 1),
]
EXTRA = [
    ("soft", "晚安，早点睡。", "耳语", True, 1),
    ("sad", "这次真的好难过。", "哭腔", True, 1),
    ("speed", "可以可以", "日常", False, 1.25),
    ("joy", "太好了，我们赢了！", "开心", False, 1),
    ("return", "收到", "自动", False, 1),
]
STYLES = ["日常", "开心", "温柔", "撒娇", "吐槽", "无奈", "俏皮", "认真", "惊讶", "哭腔", "耳语"]


def run(args):
    root = args.studio.resolve()
    python = root / "engine/venv/Scripts/python.exe"
    worker = args.worker.resolve()
    env = os.environ.copy()
    if args.eager:
        env["TYPE2VOICE_CUDA_GRAPHS"] = "0"
    started = perf_counter()
    proc = subprocess.Popen([str(python), "-I", "-B", "-X", "utf8", str(worker), str(root), args.device],
                            cwd=worker.parent, stdin=subprocess.PIPE, stdout=subprocess.PIPE, env=env)
    try:
        def receive():
            line = proc.stdout.readline()
            if not line:
                raise RuntimeError(f"worker stopped (exit={proc.poll()})")
            obj = json.loads(line)
            if obj.get("error"):
                raise RuntimeError(obj["error"])
            return obj

        initial = receive()
        load = perf_counter() - started
        print(f"load {load:.3f}s {initial}", flush=True)
        results = dict(load=load, worker=initial, trials=[])
        if args.require_graphs:
            assert initial.get("cuda_graphs"), "worker did not activate CUDA graph replay"
        previous = json.loads(args.compare.read_text(encoding="utf8")) if args.compare else None
        failures = []
        def measure(trial, test):
            name, text, mood, quality, speed = test
            request = dict(text=text, mood=mood, speed=speed, quality=quality)
            t = perf_counter()
            proc.stdin.write((json.dumps(request)+"\n").encode())
            proc.stdin.flush()
            r = receive()
            pcm = base64.b64decode(r.pop("pcm"), validate=True)
            seconds = perf_counter()-t
            assert r["rate"] == 24000 and pcm and len(pcm) % 4 == 0
            digest = hashlib.sha256(pcm).hexdigest()
            length = len(pcm) / 96000
            row = dict(trial=trial, name=name, request=request, seconds=seconds,
                       duration=length, sha256=digest, mood=r["mood"])
            if previous:
                ref = previous["trials"][len(results["trials"])]
                assert (ref["name"], ref["request"]) == (name, request)
                if digest != ref["sha256"] or r["mood"] != ref["mood"]:
                    failures.append([trial,name])
            results["trials"].append(row)
            print(f"{trial:>3} {name:<9} {seconds:.3f}s  audio {length:.2f}s  {digest[:12]}  {r['mood']}", flush=True)
            if args.output:
                args.output.write_text(json.dumps(results, ensure_ascii=False, indent=2), encoding="utf8")

        measure("1st", CASES[0])
        for trial in range(args.repeat):
            for test in CASES:
                measure(trial+1, test)
        if args.extra:
            for test in EXTRA:
                measure("ext", test)
        if args.styles:
            for i, mood in enumerate(STYLES):
                measure("sty", ("style"+str(i), "你听见了吗？", mood, i % 2 == 0, 1))
        if previous:
            assert not failures, f"PCM mismatches {failures}"
            print("identical PCM and style:",len(results["trials"]))
        for name, *_ in CASES:
            values = [x["seconds"] for x in results["trials"] if x["name"]==name and type(x["trial"]) is int]
            if values:
                print(f"{name} median {statistics.median(values):.3f}s range {min(values):.3f}-{max(values):.3f}s")
    finally:
        proc.stdin.close()
        try:
            proc.wait(12)
        except subprocess.TimeoutExpired:
            proc.kill()
            proc.wait()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--studio", type=Path, default=Path(sys.executable).resolve().parent.parent.parent.parent)
    parser.add_argument("--worker", type=Path, default=WORKER)
    parser.add_argument("--device", choices=["auto","cuda","cpu"], default="cuda")
    parser.add_argument("--repeat", type=int, default=3)
    parser.add_argument("--eager", action="store_true", help="disable graph replay")
    parser.add_argument("--require-graphs", action="store_true")
    parser.add_argument("--extra", action="store_true")
    parser.add_argument("--styles", action="store_true")
    parser.add_argument("--output", type=Path)
    parser.add_argument("--compare", type=Path)
    options = parser.parse_args()
    if options.repeat < 0 or (options.eager and options.require_graphs):
        parser.error("Expected nonnegative repeats and a single graph policy.")
    if options.compare and options.output and options.compare.resolve() == options.output.resolve():
        parser.error("Choose a different path for the new results.")
    run(options)
