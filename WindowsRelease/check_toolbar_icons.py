"""Local audit of SE2 vanilla toolbar candidates and the matching OCS decoder log.

Keep the JSON report as the reviewed baseline. No game assets are copied.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import sys

BLOCKS = {"CubeBlockDefinition", "PowerableBlockDefinition", "FunctionalBlockDefinition"}
TILES = {"ToolTileDefinition", "MultiToolTileDefinition", "VoxelHandTileDefinition",
         "ConsumableTileDefinition"}
FOLDERS = ("Armors", "Blocks", "CharacterTools", "Items", "UI/HUD", "UI/Screens/GScreen")
IMAGES = {".png", ".bmp", ".jpg", ".jpeg"}
NO_DIRECT_ICON = "Blocks/DetailingBlocks/Cube/25/DetailingCube25_LightArmorCubeBlockDefinition.def"


def scan(game, build):
    content = (game.parent / "GameData/Vanilla/Content").resolve(strict=True)
    if os.name == "nt":
        content = Path("\\\\?\\" + str(content))
    definitions, assets, consumables, issues = {}, {}, {}, []
    candidates = []
    def fail(error):
        raise error
    for directory, _, names in os.walk(content, onerror=fail):
        folder = Path(directory)
        relative = folder.relative_to(content).as_posix()
        in_scope = any(relative == root or relative.startswith(root + "/") for root in FOLDERS)
        for name in names:
            file = folder / name
            ext = file.suffix.lower()
            if ext != ".def":
                if in_scope and ext in IMAGES | {".dds", ".webp", ".tga", ".avif"}:
                    path = file.relative_to(content).as_posix()
                    if "/datapads/banners/" in path.lower():
                        continue
                    # Bare DDS files here are primarily 3D materials and LCD backgrounds.
                    # Cooked toolbar DDS data is normally inside a PNG-named resource.
                    if ext == ".dds" and not (path.startswith("UI/") or "icon" in path.lower()):
                        continue
                    if ext not in IMAGES:
                        issues.append("Review new format in decoder check: " + path)
                    assets[path] = hashlib.sha256(file.read_bytes()).hexdigest()
                continue
            with file.open("rb") as stream:
                header = stream.read(2048)
                match = re.search(rb'"\$Type"\s*:\s*"([^"]+)"', header)
                if not match:
                    issues.append("Missing definition type: " + str(file))
                    continue
                kind = match[1].decode().split(".")[-1].removesuffix("ObjectBuilder")
                if kind not in BLOCKS | TILES | {"ConsumableDefinition"}:
                    if kind.endswith("TileDefinition") or b'"UIData"' in header:
                        issues.append("Review new definition: " + kind + " " + name)
                    continue
                value = json.loads((header + stream.read()).decode("utf-8-sig"))["$Value"]
            if kind == "ConsumableDefinition":
                consumables[value["Guid"]] = value.get("Icon")
            elif kind not in BLOCKS or relative.split("/")[0] != "Templates":
                candidates.append((file.relative_to(content).as_posix(), kind, value))
    for path, kind, value in candidates:
        icon = value.get("UIData", value).get("Icon")
        if kind == "ConsumableTileDefinition":
            icon = consumables.get(value.get("Consumable"))
        if not icon and path != NO_DIRECT_ICON:
            issues.append("No direct icon: " + path)
        definitions[path] = {"id": value.get("Guid"), "type": kind, "icon": icon}
    if not definitions or not assets:
        issues.append("No toolbar candidates or images found")
    return dict(build=build, definitions=definitions, assets=assets, issues=issues)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("standard", "playtest", "output", "decode-report"):
        parser.add_argument("--" + key, type=Path, required=True)
    for key in ("standard-build", "playtest-build"):
        parser.add_argument("--" + key, required=True)
    parser.add_argument("--baseline", type=Path)
    args = parser.parse_args()
    roots = {"Single Player": (args.standard.resolve(strict=True), args.standard_build),
             "Play Test": (args.playtest.resolve(strict=True), args.playtest_build)}
    if roots["Single Player"][0] == roots["Play Test"][0]:
        parser.error("Two different game installations are required.")
    baseline = json.loads(args.baseline.read_text(encoding="utf-8")) if args.baseline else {}
    output = args.output
    output.mkdir(parents=True, exist_ok=True)
    inventory = output / "toolbar-icons.json"
    if args.baseline and args.baseline.resolve() == inventory.resolve():
        parser.error("Keep the reviewed baseline separate from this run.")
    lines = args.decode_report.read_text(encoding="utf-8-sig").splitlines()
    if not any(line.startswith("90 cells /") and line.endswith("Missing: none") for line in lines):
        parser.error("Missing or incomplete nine-row preview.")
    results, summary, changes, issues = {}, [], [], []
    for edition, (game, version) in roots.items():
        result = results[edition] = scan(game, version)
        defs = result["definitions"]
        icons = {row["icon"] for row in defs.values() if row["icon"]}
        missing = [key for key, row in defs.items() if not row["icon"]]
        decoded = f'{game}  {len(result["assets"])} decoded, 0 unsupported.'
        if [line.strip() for line in lines].count(decoded) != 1:
            issues.append(edition + " decoder report mismatch. Expected " + decoded)
        summary.append(f'{edition} {version}: {len(icons)} unique icon references, '
                       f'{len(result["assets"])} image files, {len(missing)} without direct art.')
        summary.extend("  Check inherited or runtime art for " + name for name in missing)
        issues.extend(edition + " " + issue for issue in result["issues"])
        if args.baseline:
            for section in ("definitions", "assets"):
                before, after = baseline[edition][section], result[section]
                for path in sorted(set(before) | set(after)):
                    if before.get(path) != after.get(path):
                        action = "added" if path not in before else "removed" if path not in after else "changed"
                        changes.append(f"{edition} {section} {action} {path}")
    inventory.write_text(json.dumps(results, indent=2, sort_keys=True), encoding="utf-8")
    summary.append(f"{len(changes)} changes vs reviewed baseline." if args.baseline else "Initial inventory.")
    report = "\n".join(summary + issues + changes) + "\n"
    (output / "toolbar-review.txt").write_text(report, encoding="utf-8")
    print("\n".join(summary + (issues + changes)[:10]))
    print("Full report:", output / "toolbar-review.txt")
    if issues or changes:
        sys.exit("Review toolbar changes and resolve decoder issues before accepting a new baseline.")


if __name__ == "__main__":
    main()
