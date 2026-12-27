"""Speed report from an Eychi activity log:  python tools/speed.py <log file>
One line per task: seconds from the command to the last entry of that task, screenshots, errors."""
import json, sys
from datetime import datetime


def report(lines):
    tasks = []
    for line in lines:
        try:
            e = json.loads(line)
            t, kind, text = datetime.fromisoformat(e["t"]), e["kind"], e.get("text", "")
        except (ValueError, KeyError, TypeError):
            continue  # not an activity line (mic.log, install log)
        if kind == "task":
            tasks.append({"name": text, "start": t, "end": t, "looks": 0, "errors": 0})
        elif tasks:
            task = tasks[-1]
            task["end"] = t
            task["looks"] += kind == "look" and text.startswith("screenshot")
            task["errors"] += kind == "error"
    return [(int((x["end"] - x["start"]).total_seconds()), x["looks"], x["errors"], x["name"]) for x in tasks]


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    sys.stdout.reconfigure(encoding="utf-8")
    with open(sys.argv[1], encoding="utf-8-sig", errors="replace") as f:
        rows = report(f)
    print("seconds  pictures  errors  command")
    for seconds, looks, errors, name in rows:
        print(f"{seconds:7}  {looks:8}  {errors:6}  {name[:60]}")
    print(f"{len(rows)} commands, {sum(r[0] for r in rows)} s, {sum(r[1] for r in rows)} pictures, {sum(r[2] for r in rows)} errors")
