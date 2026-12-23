"""Validate a single SE2OCS release entry before packaging or deployment."""
import re
from pathlib import Path
import sys

SECTIONS = ("New Features and Major Updates", "Minor Updates and Refinements", "Bug Fixes")

def validate(text):
    entry = re.split(r"(?m)^## (?!#)", text)
    current = entry[1] if len(entry) > 1 else text
    parts = re.split(r"(?m)^### (.+?)\s*$", current)
    if tuple(parts[1::2]) != SECTIONS:
        raise ValueError("Expected sections in this order: " + ", ".join(SECTIONS))
    if re.search(r"(?m)^- ", parts[0]):
        raise ValueError("Move the ungrouped bullets under a release heading")
    for heading, content in zip(parts[1::2], parts[2::2]):
        seen = set()
        for line in content.splitlines():
            if not line.strip():
                continue
            if line.startswith(("[","https://")):
                continue
            match = re.fullmatch(r"- \*\*([^*]+?)\.?\*\*\s+\S.*", line)
            if not match:
                raise ValueError("Use one bullet with a bold system name: " + line[:64])
            name = " ".join(match.group(1).strip().casefold().split())
            if name in seen:
                raise ValueError(f"Combine {name} into one bullet under {heading}")
            seen.add(name)
        if not seen:
            raise ValueError("Empty section: " + heading)

if __name__ == "__main__":
    for filename in sys.argv[1:] or ["VkbHosasControl/PATCH NOTES.md"]:
        validate(Path(filename).read_text(encoding="utf-8-sig"))
        print("Checked release sections and unique system labels in", filename)
