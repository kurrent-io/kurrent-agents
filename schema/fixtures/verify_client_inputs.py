"""Compare the reviewed inputs to a local kcap checkout without copying new data."""

import argparse
import json
from pathlib import Path


def select(value, pointer):
    for raw in pointer.removeprefix("/").split("/"):
        key = raw.replace("~1", "/").replace("~0", "~")
        value = value[int(key)] if isinstance(value, list) else value[key]
    return value


def matches(root, item):
    path = (root / item["path"]).resolve()
    if not path.is_relative_to(root / "test"):
        raise ValueError("Expected a client test fixture")
    text = path.read_text(encoding="utf-8")
    if "line" in item:
        text = text.splitlines()[item["line"] - 1]
    actual = json.loads(text)
    if "record" in item:
        return actual == item["record"]
    return all(select(actual, key) == value for key, value in item["fields"].items())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("checkout", type=Path)
    root = parser.parse_args().checkout.resolve()
    files = sorted(Path(__file__).with_name("histories").glob("*.json"))
    checked = 0
    changes = []
    for file in files:
        for item in json.loads(file.read_text(encoding="utf-8"))["inputs"]:
            checked += 1
            try:
                if matches(root, item):
                    continue
            except (OSError, KeyError, IndexError, ValueError, TypeError):
                pass
            changes.append(f"{file.name} -> {item['path']} (line {item.get('line', 'document')})")
    if not checked:
        raise SystemExit("No client inputs found")
    if changes:
        raise SystemExit("Review changed or missing inputs:\n" + "\n".join(changes))
    print(f"Verified {checked} inputs across {len(files)} histories.")


if __name__ == "__main__":
    main()
