"""Validate local project knowledge; no network or external dependencies."""
import argparse
import pathlib
import re
import tempfile

REQUIRED = ("SKILL.md", "AGENTS.md", "README.md", "ARCHITECTURE.md",
            "DECISIONS.md", "STATUS.md", "HANDOVER.md", "ROADMAP.md")


def validate(root):
    errors = []
    for name in REQUIRED:
        path = root / name
        if not path.is_file() or not path.read_text(encoding="utf-8").strip():
            errors.append(f"Missing or empty: {name}")
    agents = root / "AGENTS.md"
    if agents.is_file() and not re.search(r"\]\((?:\./)?SKILL\.md\)", agents.read_text(encoding="utf-8")):
        errors.append("AGENTS.md must link local SKILL.md")
    return errors


def self_test():
    with tempfile.TemporaryDirectory() as tmp:
        root = pathlib.Path(tmp)
        for name in REQUIRED:
            (root / name).write_text("# Fixture\n", encoding="utf-8")
        (root / "AGENTS.md").write_text("[Skill](SKILL.md)\n", encoding="utf-8")
        if validate(root):
            raise SystemExit("Positive fixture failed")
        for name in REQUIRED:
            path = root / name
            original = path.read_text()
            path.unlink()
            if not validate(root):
                raise SystemExit(f"Missing-file fixture failed: {name}")
            path.write_text("", encoding="utf-8")
            if not validate(root):
                raise SystemExit(f"Empty-file fixture failed: {name}")
            path.write_text(original, encoding="utf-8")
        (root / "AGENTS.md").write_text("# No discovery\n", encoding="utf-8")
        if not validate(root):
            raise SystemExit("Missing discovery fixture failed")
    print("Knowledge validation fixtures passed")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("root", nargs="?", type=pathlib.Path)
    parser.add_argument("--test", action="store_true")
    args = parser.parse_args()
    if args.test:
        self_test()
    else:
        if args.root is None:
            parser.error("root is required")
        failures = validate(args.root)
        if failures:
            raise SystemExit("\n".join(failures))
        print("Project knowledge structure passed")
