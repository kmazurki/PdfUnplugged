# Copyright (c) 2026 Krzysztof Mazurkiewicz
# SPDX-License-Identifier: MIT
"""Builds the Android app: dist/PdfUnplugged-<version>-android-arm64.apk

    python build/package_android.py

Needs the .NET 10 SDK with the Android workload (dotnet workload install android), a JDK and the Android SDK.

Signing: a published app must always be signed with the same private key, or phones refuse the update. The key and
its password stay outside the repository; tell the script about them with environment variables:

    PDFUNPLUGGED_ANDROID_KEYSTORE   path of the keystore file
    PDFUNPLUGGED_ANDROID_STOREPASS  its password
    PDFUNPLUGGED_ANDROID_KEYALIAS   name of the key in it (default: pdfunplugged)
    PDFUNPLUGGED_ANDROID_KEYPASS    password of the key (default: the same as the keystore's)

Without them the package is signed with this computer's debug key and named "...-debug-signed.apk": fine for trying it
on your own phone, not for publishing. The JDK's keytool makes such a key.
"""
import glob, os, re, shutil, struct, subprocess, sys, zipfile

sys.dont_write_bytecode = True
from package import DIST, EXE, OUT, ROOT, VERSION, clean, run  # noqa: E402

PROJECT = os.path.join(ROOT, "src", "PdfUnplugged.Android")
APP_ID = "io.github.kmazurki.pdfunplugged"
ABI = "arm64-v8a"


def signing():
    """MSBuild properties that sign with the release key, or none for the debug key."""
    store = os.environ.get("PDFUNPLUGGED_ANDROID_KEYSTORE")
    if not store:
        return []
    store = os.path.abspath(store)
    if not os.path.isfile(store):
        sys.exit(f"no keystore at {store}")
    if (os.path.realpath(store) + os.sep).lower().startswith((os.path.realpath(ROOT) + os.sep).lower()):
        sys.exit("the keystore is inside the repository: move it out, so that it can never be published by accident")
    if not os.environ.get("PDFUNPLUGGED_ANDROID_STOREPASS"):
        sys.exit("PDFUNPLUGGED_ANDROID_STOREPASS is not set")
    key_pass = "PDFUNPLUGGED_ANDROID_KEYPASS" if os.environ.get("PDFUNPLUGGED_ANDROID_KEYPASS") else "PDFUNPLUGGED_ANDROID_STOREPASS"
    # "env:" makes the build read the passwords itself: they never appear on a command line or in a log.
    return ["-p:AndroidKeyStore=true", f"-p:AndroidSigningKeyStore={store}",
            f"-p:AndroidSigningKeyAlias={os.environ.get('PDFUNPLUGGED_ANDROID_KEYALIAS') or 'pdfunplugged'}",
            "-p:AndroidSigningStorePass=env:PDFUNPLUGGED_ANDROID_STOREPASS", f"-p:AndroidSigningKeyPass=env:{key_pass}"]


def build_tool(name):
    """A tool from the newest build-tools of the Android SDK."""
    homes = [os.environ.get(v) for v in ("AndroidSdkDirectory", "ANDROID_HOME", "ANDROID_SDK_ROOT")] + [
        os.path.join(os.environ.get("LOCALAPPDATA", ""), "Android", "Sdk"), os.path.expanduser("~/Library/Android/sdk"), os.path.expanduser("~/Android/Sdk")]
    for home in filter(None, homes):
        found = [p for p in glob.glob(os.path.join(home, "build-tools", "*", name + ".exe")) + glob.glob(os.path.join(home, "build-tools", "*", name))
                 if re.fullmatch(r"[\d.]+", os.path.basename(os.path.dirname(p)))]
        if found:
            return max(found, key=lambda p: [int(x) for x in os.path.basename(os.path.dirname(p)).split(".")])
    sys.exit(f"{name} not found: install the Android SDK build-tools, or set ANDROID_HOME")


def check(apk):
    """The promises the app makes, checked on the finished package."""
    manifest = subprocess.run([build_tool("aapt2"), "dump", "badging", apk], check=True, capture_output=True, text=True, encoding="utf-8").stdout
    name, code, version = re.search(r"package: name='([^']*)' versionCode='(\d+)' versionName='([^']*)'", manifest).groups()
    major, minor, patch = map(int, VERSION.split("."))
    if (name, version, int(code)) != (APP_ID, VERSION, major * 10000 + minor * 100 + patch):
        sys.exit(f"unexpected identity: {name} {version} ({code})")
    # AndroidX gives every app a private permission of its own name; anything else would need explaining.
    extra = [p for p in re.findall(r"uses-permission[^:]*: name='([^']*)'", manifest) if not p.startswith(APP_ID + ".")]
    if extra:
        sys.exit(f"the app must not ask for permissions, but wants {', '.join(extra)}")
    if "application-debuggable" in manifest:
        sys.exit("this is a debug build")
    with zipfile.ZipFile(apk) as z:
        names = z.namelist()
        for needed in (f"lib/{ABI}/libpdfium.so", "assets/LICENSE.txt", "assets/licences/PDFium - pdfium.txt", "assets/licences/PDFiumCore.txt", "assets/licences/Microsoft .NET.txt"):
            if needed not in names:
                sys.exit(f"{needed} is missing from the package")
        libs = [n for n in names if n.startswith("lib/")]
        if other := [n for n in libs if not n.startswith(f"lib/{ABI}/")]:
            sys.exit(f"unexpected native code: {other}")
        for lib in libs:  # phones with 16 KB memory pages refuse libraries aligned for less
            data = z.read(lib)
            offset, size, count = struct.unpack_from("<Q", data, 32)[0], *struct.unpack_from("<HH", data, 54)
            for i in range(count):
                kind, _, _, _, _, _, _, align = struct.unpack_from("<IIQQQQQQ", data, offset + i * size)
                if kind == 1 and align < 16384:
                    sys.exit(f"{lib} is aligned to {align} bytes, not 16 KB")


def check_paths():
    """Compilers write the folders of the build into the code: nobody needs to know how they are named here."""
    home = os.path.expanduser("~").lower().encode()
    code = glob.glob(os.path.join(OUT, "android", "obj", "Release", "**", "linked", "**", "*.dll"), recursive=True)
    if not code:
        sys.exit("found no code to check for private paths")
    if found := sorted({os.path.basename(p) for p in code if home in open(p, "rb").read().lower()}):
        sys.exit(f"these files name folders of this computer: {', '.join(found)}")


def main():
    if len(sys.argv) > 1:
        sys.exit(__doc__)
    keys = signing()
    out = os.path.join(OUT, "android-package")
    clean(out)
    os.environ.setdefault("PDFUNPLUGGED_BUILD_OUT", OUT)  # obj and bin stay outside the repo too
    for left in ("obj", "bin"):  # an incremental build leaves out files that Java libraries bring along
        clean(os.path.join(OUT, "android", left, "Release"))
    os.environ["PathMap"] = f"{ROOT}=/src,{OUT}=/out"  # MSBuild takes it from here; see check_paths
    run("dotnet", "publish", PROJECT, "-c", "Release", "-o", out, *keys)
    apk = os.path.join(out, APP_ID + "-Signed.apk")
    check(apk)
    check_paths()
    os.makedirs(DIST, exist_ok=True)
    target = os.path.join(DIST, f"{EXE}-{VERSION}-android-arm64{'' if keys else '-debug-signed'}.apk")
    shutil.copyfile(apk, target)
    print(f"{target}  ({os.path.getsize(target) / 1e6:.1f} MB)")
    if not keys:
        print("Signed with this computer's debug key: for testing only, do not publish it.")


if __name__ == "__main__":
    main()
