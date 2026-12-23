# Copyright (c) 2026 Krzysztof Mazurkiewicz
# SPDX-License-Identifier: MIT
"""Builds release packages for PDF Unplugged.

    python build/package.py [win-x64 linux-x64 osx-x64 osx-arm64]

Outputs go to dist/; win-x64 also gets a setup.exe when Inno Setup 6 is installed. Each build is self-contained (no .NET needed on the target) and trimmed.
macOS builds get PDFium 151 (the newest build that still runs on macOS 12 Monterey), and every
Mach-O file is checked to require macOS 12.0 or older.
"""
import base64, hashlib, io, os, shutil, tempfile, struct, subprocess, sys, tarfile, urllib.request, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APP = "PDF Unplugged"
EXE = "PdfUnplugged"
CSPROJ = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "src", "PdfUnplugged", "PdfUnplugged.csproj")


def read_version(csproj=CSPROJ):
    """The app version: <Version> in PdfUnplugged.csproj is the only place it is written (build/bump.py changes it)."""
    import re
    m = re.search(r"<Version>\s*(\d+\.\d+\.\d+)\s*</Version>", open(csproj, encoding="utf-8").read())
    if not m:
        sys.exit(f"no <Version>x.y.z</Version> in {csproj}")
    return m.group(1)


VERSION = read_version()
MAC_MIN = (12, 0)
MAC_PDFIUM = "151.0.7920"
# SHA-512 of that .nupkg, as published in nuget.org's catalog (packageHash, base64). Bump both together.
MAC_PDFIUM_SHA512 = "E8R+FMHgsuKICxc7WOTPTWyINtpIwqElpDo9K/sYQqt35SwXkg5vFqMpoxi0BOgQZksUrS6Uqn/XCeirN0+CVg=="
DEBUG_ONLY = ("mscordaccore", "mscordbi", "Microsoft.DiaSymReader", "createdump", "libmscordaccore", "libmscordbi")

# Intermediate output stays outside the repo: OneDrive (where the repo lives) locks files it is syncing.
OUT = os.environ.get("PDFUNPLUGGED_BUILD_OUT") or os.path.join(tempfile.gettempdir(), "PdfUnplugged-build")
DIST = os.path.join(ROOT, "dist")
CACHE = os.path.join(ROOT, "build", "cache")


def run(*args):
    print("+", " ".join(args), flush=True)
    env = dict(os.environ, DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1")
    subprocess.run(args, check=True, cwd=ROOT, env=env)


def clean(path):
    """Delete a folder, retrying: OneDrive or antivirus may hold a file for a moment."""
    import stat, time
    for attempt in range(10):
        if not os.path.exists(path):
            return
        shutil.rmtree(path, onexc=lambda fn, p, e: (os.chmod(p, stat.S_IWRITE), fn(p)) if os.path.exists(p) else None)
        if os.path.exists(path):
            time.sleep(0.5 * (attempt + 1))
    raise SystemExit(f"Could not delete {path}; close anything using it and retry.")


def publish(rid):
    out = os.path.join(OUT, rid)
    clean(out)
    run("dotnet", "publish", "src/PdfUnplugged", "-c", "Release", "-r", rid, "--self-contained", "true",
        "-p:PublishTrimmed=true", f"-p:Version={VERSION}", "-o", out)
    for name in os.listdir(out):
        if name.endswith((".pdb", ".dbg", ".dwarf")) or name.startswith(DEBUG_ONLY):
            os.remove(os.path.join(out, name))
    write_notices(out, rid)
    shutil.copyfile(os.path.join(ROOT, "LICENSE"), os.path.join(out, "LICENSE.txt"))
    return out


def nuget_dir(package):
    """Newest cached version folder of a NuGet package."""
    root = os.environ.get("NUGET_PACKAGES") or os.path.join(os.path.expanduser("~"), ".nuget", "packages")
    folder = os.path.join(root, package.lower())
    versions = sorted(os.listdir(folder), key=lambda v: [int(x) if x.isdigit() else 0 for x in v.replace("-", ".").split(".")])
    return os.path.join(folder, versions[-1])


def write_notices(out, rid):
    """THIRD-PARTY-NOTICES.txt: our header plus the licence files shipped inside the packages."""
    parts = [open(os.path.join(ROOT, "build", "notices-header.txt"), encoding="utf-8").read()]
    runtime = nuget_dir(f"microsoft.netcore.app.runtime.{rid}")
    angle = [("ANGLE", os.path.join(nuget_dir("avalonia.angle.windows.natives"), "LICENSE"))] if rid.startswith("win") else []
    for title, path in (("PDFiumCore", os.path.join(ROOT, "build", "licenses", "PDFiumCore.txt")),
                        *angle,
                        ("SkiaSharp", os.path.join(nuget_dir("skiasharp"), "LICENSE.txt")),
                        ("HarfBuzzSharp", os.path.join(nuget_dir("harfbuzzsharp"), "LICENSE.txt")),
                        (".NET runtime", os.path.join(runtime, "LICENSE.TXT")),
                        (".NET runtime third-party notices", os.path.join(runtime, "THIRD-PARTY-NOTICES.TXT"))):
        with open(path, encoding="utf-8", errors="replace") as f:
            parts.append(f"\n\n{'=' * 78}\n{title}\n{'=' * 78}\n\n" + f.read().strip() + "\n")
    # PDFium and the libraries inside it: the exact texts shipped with the PDFium build in this package.
    pdfium = MAC_PDFIUM if rid.startswith("osx") else os.path.basename(nuget_dir("bblanchon.pdfium.win32"))
    folder = os.path.join(ROOT, "build", "licenses", f"pdfium-{pdfium}")
    if not os.path.isdir(folder):
        sys.exit(f"missing licence texts for PDFium {pdfium}: copy LICENSE and licenses/ from the "
                 f"chromium/{pdfium.split('.')[-1]} release of bblanchon/pdfium-binaries into {folder}")
    for name in sorted(os.listdir(folder)):
        raw = open(os.path.join(folder, name), "rb").read()
        try: text = raw.decode("utf-8")
        except UnicodeDecodeError: text = raw.decode("cp1252")
        title = "PDFium binary build (bblanchon/pdfium-binaries)" if name == "pdfium-binaries.txt" else \
            f"PDFium component: {name[:-4] if name.endswith('.txt') else name}"
        parts.append(f"\n\n{'=' * 78}\n{title}\n{'=' * 78}\n\n" + text.replace("\r\n", "\n").strip() + "\n")
    with open(os.path.join(out, "THIRD-PARTY-NOTICES.txt"), "w", encoding="utf-8", newline="\r\n" if rid.startswith("win") else "\n") as f:
        f.write("".join(parts))


def find_iscc():
    candidates = [os.environ.get("ISCC", ""),
                  os.path.join(os.environ.get("LOCALAPPDATA", ""), "Programs", "Inno Setup 6", "ISCC.exe"),
                  r"C:\Program Files (x86)\Inno Setup 6\ISCC.exe", r"C:\Program Files\Inno Setup 6\ISCC.exe"]
    return next((c for c in candidates if c and os.path.isfile(c)), None)


def size_mb(path):
    total = sum(os.path.getsize(os.path.join(d, f)) for d, _, fs in os.walk(path) for f in fs)
    return total / 1048576


# ------------------------------------------------------------------ Mach-O checks

def macho_info(data, off=0):
    """(minos tuple or None, has_signature) for a thin Mach-O at off."""
    magic = struct.unpack_from("<I", data, off)[0]
    if magic not in (0xFEEDFACF, 0xFEEDFACE):
        return None
    ncmds = struct.unpack_from("<I", data, off + 16)[0]
    p = off + (32 if magic == 0xFEEDFACF else 28)
    minos, signed = None, False
    for _ in range(ncmds):
        cmd, size = struct.unpack_from("<II", data, p)
        if cmd == 0x32:
            v = struct.unpack_from("<I", data, p + 12)[0]
            minos = (v >> 16, (v >> 8) & 255)
        elif cmd == 0x24:
            v = struct.unpack_from("<I", data, p + 8)[0]
            minos = (v >> 16, (v >> 8) & 255)
        elif cmd == 0x1D:
            signed = True
        p += size
    return minos, signed


def macho_slices(data):
    if data[:4] == b"\xca\xfe\xba\xbe":
        n = struct.unpack_from(">I", data, 4)[0]
        return [macho_info(data, struct.unpack_from(">iiIII", data, 8 + 20 * i)[2]) for i in range(n)]
    r = macho_info(data)
    return [r] if r else []


def check_mac(folder):
    problems, unsigned = [], []
    for name in sorted(os.listdir(folder)):
        path = os.path.join(folder, name)
        if not os.path.isfile(path):
            continue
        with open(path, "rb") as f:
            data = f.read()
        for info in macho_slices(data):
            if info is None:
                continue
            minos, signed = info
            if minos and minos > MAC_MIN:
                problems.append(f"{name} needs macOS {minos[0]}.{minos[1]}")
            if not signed:
                unsigned.append(name)
    if problems:
        raise SystemExit("macOS compatibility check failed:\n  " + "\n  ".join(problems))
    return sorted(set(unsigned))


def mac_pdfium(rid):
    """libpdfium.dylib from bblanchon.PDFium.macOS 151 (universal), cached."""
    os.makedirs(CACHE, exist_ok=True)
    pkg = os.path.join(CACHE, f"bblanchon.pdfium.macos.{MAC_PDFIUM}.nupkg")
    if not os.path.exists(pkg):
        url = f"https://api.nuget.org/v3-flatcontainer/bblanchon.pdfium.macos/{MAC_PDFIUM}/bblanchon.pdfium.macos.{MAC_PDFIUM}.nupkg"
        print("+ download", url, flush=True)
        urllib.request.urlretrieve(url, pkg + ".part")
        os.replace(pkg + ".part", pkg)
    with open(pkg, "rb") as f:
        actual = base64.b64encode(hashlib.sha512(f.read()).digest()).decode()
    if actual != MAC_PDFIUM_SHA512:
        os.remove(pkg)  # never reuse a bad copy
        raise SystemExit(f"PDFium for macOS failed its checksum (got SHA-512 {actual}); refusing to package it.")
    with zipfile.ZipFile(pkg) as z:
        return z.read(f"runtimes/{rid}/native/libpdfium.dylib")


# ------------------------------------------------------------------ archives with Unix permissions

def is_exec(name):
    return name == EXE or name.endswith((".dylib", ".so")) or name.startswith("lib") and ".so" in name


def zip_tree(zip_path, src, arcroot, unix=False):
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for d, _, files in os.walk(src):
            for f in sorted(files):
                full = os.path.join(d, f)
                rel = os.path.relpath(full, src).replace("\\", "/")
                info = zipfile.ZipInfo(f"{arcroot}/{rel}")
                info.compress_type = zipfile.ZIP_DEFLATED
                if unix:
                    info.create_system = 3
                    info.external_attr = ((0o755 if is_exec(f) else 0o644) | 0o100000) << 16
                with open(full, "rb") as fh:
                    z.writestr(info, fh.read())


def tar_tree(tar_path, src, arcroot):
    with tarfile.open(tar_path, "w:gz", compresslevel=9) as t:
        for d, _, files in os.walk(src):
            for f in sorted(files):
                full = os.path.join(d, f)
                rel = os.path.relpath(full, src).replace("\\", "/")
                ti = t.gettarinfo(full, f"{arcroot}/{rel}")
                ti.mode = 0o755 if is_exec(f) or f.endswith(".sh") else 0o644
                ti.uid = ti.gid = 0
                ti.uname = ti.gname = "root"
                with open(full, "rb") as fh:
                    t.addfile(ti, fh)


# ------------------------------------------------------------------ per platform

def package_windows(rid):
    out = publish(rid)
    shutil.copy(os.path.join(ROOT, "build", "windows", "README.txt"), out)
    target = os.path.join(DIST, f"PdfUnplugged-{VERSION}-{rid}.zip")
    zip_tree(target, out, APP)
    iscc = find_iscc()
    if not iscc:
        print("  note: Inno Setup 6 not found (winget install JRSoftware.InnoSetup) - installer skipped")
        return out, target
    # Compile outside the (OneDrive-synced) repo: sync/antivirus can lock the fresh .exe while ISCC stamps it.
    staging = os.path.join(OUT, "setup")
    os.makedirs(staging, exist_ok=True)
    name = f"PdfUnplugged-{VERSION}-{rid}-setup.exe"
    run(iscc, "/Q", f"/DVersion={VERSION}", f"/DSourceDir={out}", f"/DOutputDir={staging}",
        os.path.join(ROOT, "build", "windows", "installer.iss"))
    shutil.copyfile(os.path.join(staging, name), os.path.join(DIST, name))
    return out, os.path.join(DIST, name)


def package_linux(rid):
    out = publish(rid)
    for f in ("install.sh", "pdf-unplugged.desktop", "README.txt"):
        shutil.copy(os.path.join(ROOT, "build", "linux", f), out)
    shutil.copy(os.path.join(ROOT, "src", "PdfUnplugged", "Assets", "app.png"), os.path.join(out, "pdf-unplugged.png"))
    target = os.path.join(DIST, f"PdfUnplugged-{VERSION}-{rid}.tar.gz")
    tar_tree(target, out, "PdfUnplugged")
    return out, target


def package_macos(rid):
    out = publish(rid)
    with open(os.path.join(out, "libpdfium.dylib"), "wb") as f:
        f.write(mac_pdfium(rid))
    unsigned = check_mac(out)

    bundle = os.path.join(OUT, f"{rid}-bundle", f"{APP}.app")
    clean(os.path.dirname(bundle))
    macos = os.path.join(bundle, "Contents", "MacOS")
    res = os.path.join(bundle, "Contents", "Resources")
    shutil.copytree(out, macos)
    os.makedirs(res)
    shutil.copy(os.path.join(ROOT, "build", "macos", "app.icns"), res)
    with open(os.path.join(ROOT, "build", "macos", "Info.plist"), encoding="utf-8") as f:
        plist = f.read().replace("$VERSION", VERSION)
    with open(os.path.join(bundle, "Contents", "Info.plist"), "w", encoding="utf-8", newline="\n") as f:
        f.write(plist)

    stage = os.path.join(OUT, f"{rid}-stage")
    clean(stage)
    os.makedirs(stage)
    shutil.copytree(bundle, os.path.join(stage, f"{APP}.app"))
    for f in ("README.txt", "Open PDF Unplugged.command"):
        shutil.copy(os.path.join(ROOT, "build", "macos", f), stage)
    staged_app = os.path.join(stage, f"{APP}.app")
    if sys.platform == "darwin":
        # A local (ad-hoc) signature over the whole bundle. Without one, macOS reports a downloaded app as
        # "damaged" and offers no way to open it; with one it asks for "Open Anyway" in Privacy & Security.
        # Only Apple's paid Developer ID removes the prompt entirely.
        run("codesign", "--force", "--deep", "--sign", "-", staged_app)
        run("codesign", "--verify", "--deep", "--strict", "--verbose=2", staged_app)
        unsigned = []
    target = os.path.join(DIST, f"PdfUnplugged-{VERSION}-{rid}.zip")
    if sys.platform == "darwin":
        # ditto zips like Finder's Compress: it keeps the extended attributes that hold the signatures of the
        # non-program files in Contents/MacOS (a plain zip drops them and the signature no longer verifies).
        os.chmod(os.path.join(stage, "Open PDF Unplugged.command"), 0o755)
        if os.path.exists(target):
            os.remove(target)
        run("ditto", "-c", "-k", "--sequesterRsrc", stage, target)
        return out, target
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for d, _, files in os.walk(stage):
            for f in sorted(files):
                full = os.path.join(d, f)
                rel = os.path.relpath(full, stage).replace("\\", "/")
                info = zipfile.ZipInfo(rel)
                info.compress_type = zipfile.ZIP_DEFLATED
                info.create_system = 3
                executable = is_exec(f) or f.endswith(".command")
                info.external_attr = ((0o755 if executable else 0o644) | 0o100000) << 16
                with open(full, "rb") as fh:
                    z.writestr(info, fh.read())
    if unsigned:
        print(f"  note: built off macOS, so not signed (macOS will call it damaged; the .command helper signs it "
              f"on first run). Build on a Mac to sign: {', '.join(unsigned)}")
    return out, target


def main(rids):
    os.makedirs(DIST, exist_ok=True)
    results = []
    for rid in rids:
        fn = package_windows if rid.startswith("win") else package_linux if rid.startswith("linux") else package_macos
        out, target = fn(rid)
        results.append((rid, size_mb(out), os.path.getsize(target) / 1048576, target))
    print()
    for rid, unpacked, packed, target in results:
        print(f"{rid:10} {unpacked:6.1f} MB unpacked  {packed:6.1f} MB download  {os.path.relpath(target, ROOT)}")


if __name__ == "__main__":
    main(sys.argv[1:] or ["win-x64", "linux-x64", "osx-x64", "osx-arm64"])
