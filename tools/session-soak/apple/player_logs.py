"""Identify unhandled Unity exceptions in the per-process player logs."""
from pathlib import Path
import re

EXCEPTION = re.compile(
    r'^(?:[0-9.]+\t\d+\t)?((?:[\w.]+\.)?[A-Z]\w*Exception|Exception|Unhandled Exception):',
    re.MULTILINE,
)

def player_exception(directory: Path):
    for path in sorted(directory.glob('*.log')):
        match = EXCEPTION.search(path.read_text(errors='replace'))
        if match:
            return path.name, match.group(1)
    return None
