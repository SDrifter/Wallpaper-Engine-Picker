"""Build runtime.zip using the picker's dedicated Windows import environment."""
from importlib.metadata import distribution
from pathlib import Path
import sys
import sysconfig
import zipfile

base = Path(sys.base_prefix)
site = Path(sysconfig.get_path("purelib")).resolve()
if sys.prefix == sys.base_prefix or sys.platform != "win32":
    raise SystemExit("Use the installed Windows import-runtime/Scripts/python.exe.")
with zipfile.ZipFile(sys.argv[1], "x", zipfile.ZIP_DEFLATED, compresslevel=5) as bundle:
    for path in [base / "python.exe", base / "LICENSE.txt", *base.glob("*.dll"), *(base / "DLLs").glob("*")]:
        if path.is_file():
            bundle.write(path, path.relative_to(base))
    for path in (base / "Lib").rglob("*"):
        exclude = {"site-packages", "__pycache__", "test", "tests", "idlelib", "tkinter", "ensurepip"}
        if path.is_file() and not exclude.intersection(path.relative_to(base / "Lib").parts):
            bundle.write(path, path.relative_to(base))
    for name in ["numpy", "opencv-python-headless", "Pillow", "pywin32", "imageio-ffmpeg"]:
        package = distribution(name)
        for entry in package.files:
            path = Path(package.locate_file(entry)).resolve()
            if path.is_file() and path.is_relative_to(site) and "__pycache__" not in path.parts and path.suffix != ".pyc":
                bundle.write(path, "Lib/site-packages/" + path.relative_to(site).as_posix())
