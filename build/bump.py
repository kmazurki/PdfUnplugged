# Copyright (c) 2026 Krzysztof Mazurkiewicz
# SPDX-License-Identifier: MIT
"""Make a release: set the new version, commit it and tag it with the release notes.

    python build/bump.py patch          # 1.1.0 -> 1.1.1  bug fixes only
    python build/bump.py minor          # 1.1.0 -> 1.2.0  new features, nothing breaks
    python build/bump.py major          # 1.1.0 -> 2.0.0  something users rely on changes or goes away
    python build/bump.py 1.4.0          # an exact version
    python build/bump.py tag            # tag the current version as it is (no version change)

Options: --notes "text" or --notes-file FILE for the release notes (otherwise git opens your editor for
the tag message); --dry-run shows what would happen. Nothing is pushed: the script prints the push command,
and pushing the tag makes GitHub build, sign and publish the release.
"""
import argparse, os, re, subprocess, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
sys.dont_write_bytecode = True  # importing package.py must not leave a __pycache__ in the repo
sys.path.insert(0, os.path.join(ROOT, "build"))
from package import CSPROJ, read_version  # noqa: E402


def git(*args, capture=False):
    r = subprocess.run(["git", *args], cwd=ROOT, text=True, capture_output=capture)
    if r.returncode:
        sys.exit(f"git {' '.join(args)} failed" + (f":\n{r.stderr.strip()}" if capture else ""))
    return r.stdout.strip() if capture else ""


def next_version(current, how):
    major, minor, patch = map(int, current.split("."))
    if how == "major": return f"{major + 1}.0.0"
    if how == "minor": return f"{major}.{minor + 1}.0"
    if how == "patch": return f"{major}.{minor}.{patch + 1}"
    if how == "tag": return current
    if re.fullmatch(r"\d+\.\d+\.\d+", how):
        if tuple(map(int, how.split("."))) <= (major, minor, patch):
            sys.exit(f"{how} is not newer than the current version {current}")
        return how
    sys.exit(f"expected patch, minor, major, tag or x.y.z, not {how!r}")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("how")
    notes = ap.add_mutually_exclusive_group()
    notes.add_argument("--notes")
    notes.add_argument("--notes-file")
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()

    current = read_version()
    new = next_version(current, a.how)
    tag = f"v{new}"
    if git("status", "--porcelain", capture=True):
        sys.exit("commit or stash your changes first: a release must be exactly what is committed")
    branch = git("rev-parse", "--abbrev-ref", "HEAD", capture=True)
    if branch != "main":
        sys.exit(f"releases are made from main, not {branch}")
    if git("tag", "--list", tag, capture=True):
        sys.exit(f"{tag} already exists")

    print(f"{current} -> {new}" if new != current else f"tagging {current}")
    if a.dry_run:
        print(f"would {'set <Version> in PdfUnplugged.csproj, commit and ' if new != current else ''}create tag {tag}")
        return

    if new != current:
        text = open(CSPROJ, encoding="utf-8").read()
        text = re.sub(r"<Version>\s*\d+\.\d+\.\d+\s*</Version>", f"<Version>{new}</Version>", text, count=1)
        open(CSPROJ, "w", encoding="utf-8", newline="").write(text)
        git("add", CSPROJ)
        git("commit", "-q", "-m", f"release: {tag}")

    if a.notes is not None:
        git("tag", "-a", tag, "-m", a.notes)
    elif a.notes_file:
        git("tag", "-a", tag, "-F", a.notes_file)
    else:
        git("tag", "-a", tag)  # opens the editor for the release notes
    print(f"\nReady. To publish: git push origin main {tag}")


if __name__ == "__main__":
    main()
