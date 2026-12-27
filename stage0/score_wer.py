#!/usr/bin/env python3
"""
Eychi Stage 0 scorer: how many words did each speech service get wrong?

Usage:
    python score_wer.py results.csv

results.csv needs these columns:
    id, reference, service, hypothesis
      reference  = what you SAID (copy from commands_uz.csv, latin or cyrillic column)
      service    = name of the service you tested (e.g. aisha, azure, elevenlabs)
      hypothesis = what the service WROTE
One row per (command, service). Lower WER = better. 0% is perfect.
"""
import csv
import re
import sys
from collections import defaultdict

# Different keyboards use different apostrophes in Uzbek (o', o‘, oʻ, o’). Treat them as the same.
APOSTROPHES = "’‘ʻʼ`´'"


def normalize(text: str) -> list[str]:
    text = text.lower()
    for ch in APOSTROPHES:
        text = text.replace(ch, "'")
    text = re.sub(r"[^\w']+", " ", text, flags=re.UNICODE)  # drop punctuation
    return text.split()


def edit_distance(ref: list[str], hyp: list[str]) -> int:
    prev = list(range(len(hyp) + 1))
    for i, r in enumerate(ref, 1):
        cur = [i]
        for j, h in enumerate(hyp, 1):
            cur.append(min(prev[j] + 1, cur[j - 1] + 1, prev[j - 1] + (r != h)))
        prev = cur
    return prev[-1]


def main(path: str) -> None:
    errors = defaultdict(int)
    words = defaultdict(int)
    with open(path, encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            ref, hyp = normalize(row["reference"]), normalize(row["hypothesis"])
            errors[row["service"]] += edit_distance(ref, hyp)
            words[row["service"]] += len(ref)

    print(f"{'service':<20}{'words':>8}{'errors':>8}{'WER %':>9}")
    for service in sorted(errors, key=lambda s: errors[s] / max(words[s], 1)):
        wer = 100 * errors[service] / max(words[service], 1)
        print(f"{service:<20}{words[service]:>8}{errors[service]:>8}{wer:>9.1f}")


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    main(sys.argv[1])
