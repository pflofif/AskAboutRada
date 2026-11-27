"""Progress and time left of a long model run, read from its log.

Understands both logs:
  - `Rada.Pipeline analyze`:  "607/616 <speech_id> run 3: ok after 1 attempt(s), 8.9 s"
  - the spike m3_local_llm.py: "88/92 run 0 30.7s valid=True con quotes={...}"
A resumed run appends to the same log after a line starting with "=== resumed"; its counter starts again from
what is left, and the totals here add up across resumes.

    python -I -X utf8 .claude/skills/rada-long-run/scripts/eta.py data/logs/analyze-m3-2026-11-16.log [--window 20]
"""

import argparse
import collections
import datetime
import os
import re
import statistics
import sys

ANALYZE = re.compile(r"^\s*(\d+)/(\d+) \S+ run (\d+): (\w+) after (\d+) attempt\(s\), ([\d.,]+) s\s*$")
SPIKE = re.compile(r"^\s*(\d+)/(\d+) run (\d+) ([\d.,]+)s valid=(\w+)")
SPIKE_START = re.compile(r"speeches x (\d+) runs")
VRAM = re.compile(r"Only (\d+) ?% of (\S+) is in VRAM")
STOPPED = re.compile(r"Stopped by .* after (\d+) calls; (\d+) are left")
FINISHED = re.compile(r"Command '(\S+)' (succeeded|failed|was cancelled)")
REJECTED = re.compile(r"(\S+ \S+ \S+): (\d+) speeches with a stance, (\d+) arguments, (\d+) quotes rejected \(([\d.,]+ ?%)\)")


def number(text):
    return float(text.replace(",", "."))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("log")
    parser.add_argument("--window", type=int, default=20, help="recent calls the speed is taken from")
    args = parser.parse_args()

    segments = [[]]
    with open(args.log, encoding="utf-8", errors="replace") as f:
        for line in f:
            if line.startswith("=== resumed"):
                segments.append([])
            segments[-1].append(line.rstrip("\n"))

    kind = None
    first_total = None
    seconds, statuses, repaired, vram, notes = [], collections.Counter(), 0, [], []
    done_now = total_now = 0
    runs_per_speech = 1

    for segment in segments:
        for line in segment:
            if m := ANALYZE.match(line):
                kind = "analyze"
                done_now, total_now = int(m[1]), int(m[2])
                first_total = first_total or total_now
                statuses[m[4]] += 1
                repaired += int(m[5]) > 1
                seconds.append(number(m[6]))
            elif m := SPIKE.match(line):
                kind = "spike"
                done_now, total_now = int(m[1]), int(m[2])
                first_total = first_total or total_now
                runs_per_speech = max(runs_per_speech, int(m[3]) + 1)
                statuses["valid" if m[5] == "True" else "invalid"] += 1
                seconds.append(number(m[4]))
            elif m := SPIKE_START.search(line):
                runs_per_speech = max(runs_per_speech, int(m[1]))
            elif m := VRAM.search(line):
                vram.append(f"{m[2]} only {m[1]} % in VRAM")
            elif m := STOPPED.search(line):
                notes.append(f"stopped by a limit after {m[1]} calls, {m[2]} left")
            elif m := FINISHED.search(line):
                notes.append(f"command '{m[1]}' {m[2]}")
            elif m := REJECTED.search(line):
                notes.append(f"verify-quotes {m[1]}: {m[2]} speeches, {m[3]} arguments, {m[4]} rejected ({m[5]})")

    if not seconds:
        print("no calls in the log yet")
        tail = [l for l in segments[-1] if l.strip()][-3:]
        print("\n".join("  " + l for l in tail))
        return

    recent = seconds[-args.window:]
    mean = statistics.mean(recent)
    if kind == "analyze":
        left = total_now - done_now
        total = first_total
    else:
        # The spike counts speeches; each one has `runs_per_speech` lines.
        left = (total_now - done_now) * runs_per_speech
        total = first_total * runs_per_speech
    done = total - left

    finished = any(n.startswith("command") for n in notes) or left == 0
    age = datetime.datetime.now() - datetime.datetime.fromtimestamp(os.path.getmtime(args.log))

    print(f"{kind}: {done}/{total} calls ({100 * done / total:.1f} %), {len(segments) - 1} resume(s)")
    print(f"speed: {mean:.1f} s per call over the last {len(recent)} (whole log {statistics.mean(seconds):.1f} s)")
    if not finished:
        eta = datetime.timedelta(seconds=round(left * mean))
        at = datetime.datetime.now() + eta
        print(f"left: {left} calls, about {eta} at this speed, around {at:%Y-%m-%d %H:%M}")
        if age.total_seconds() > max(300, 5 * mean):
            print(f"WARNING: no new line for {age}; the run may have stopped, or an Ollama runner hung after sleep")
    print("outcomes: " + ", ".join(f"{k} {v}" for k, v in statuses.most_common()) + (f", repaired {repaired}" if repaired else ""))
    for v in vram:
        print("warning: " + v)
    for n in notes:
        print(n)


if __name__ == "__main__":
    sys.exit(main())
