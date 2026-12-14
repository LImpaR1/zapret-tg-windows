import argparse
import csv
from email.parser import BytesParser
from pathlib import Path, PurePosixPath
from tempfile import NamedTemporaryFile
from zipfile import ZIP_DEFLATED, ZipFile

SITE_PACKAGES = "Lib/site-packages/"


def distribution(archive, prefix):
    candidates = [
        name for name in archive.namelist()
        if name.startswith(prefix + "tg_ws_proxy-") and name.endswith(".dist-info/METADATA")
    ]
    if len(candidates) != 1:
        raise ValueError(f"Expected one TG WS Proxy distribution in {archive.filename}")
    path = candidates[0]
    return path.rsplit("/", 1)[0], BytesParser().parsebytes(archive.read(path))


def validate_wheel_path(path):
    if (
        PurePosixPath(path).is_absolute()
        or any(part in {"", ".", ".."} for part in path.split("/"))
        or "\\" in path
        or ":" in path
    ):
        raise ValueError(f"Invalid wheel path: {path}")


def repack(payload, wheel, output):
    if output.resolve() in (payload.resolve(), wheel.resolve()):
        raise ValueError("Choose a new path for the output bundle.")
    with ZipFile(payload) as old, ZipFile(wheel) as new:
        old_dist, old_metadata = distribution(old, SITE_PACKAGES)
        _, new_metadata = distribution(new, "")
        if sorted(old_metadata.get_all("Requires-Dist", [])) != sorted(new_metadata.get_all("Requires-Dist", [])):
            raise ValueError("Proxy dependencies changed. Rebuild the embedded Python environment first.")

        record = old.read(old_dist + "/RECORD").decode("utf-8").splitlines()
        previous_files = {
            SITE_PACKAGES + row[0] for row in csv.reader(record)
            if not row[0].startswith("../")
        }
        wheel_files = [name for name in new.namelist() if not name.endswith("/")]
        for name in wheel_files:
            validate_wheel_path(name)
        retained = [
            item for item in old.infolist()
            if item.filename not in previous_files and not item.filename.startswith(old_dist + "/")
        ]
        if {item.filename for item in retained} & {SITE_PACKAGES + name for name in wheel_files}:
            raise ValueError("The new wheel overlaps files owned by another package.")

        with NamedTemporaryFile(dir=output.parent, suffix=".zip", delete=False) as temporary:
            staged = Path(temporary.name)
        try:
            with ZipFile(staged, "w", ZIP_DEFLATED, compresslevel=6) as result:
                for item in retained:
                    result.writestr(item, old.read(item))
                for name in wheel_files:
                    result.writestr(SITE_PACKAGES + name, new.read(name))
            with ZipFile(staged) as result:
                if result.testzip():
                    raise ValueError("The application payload failed its ZIP integrity check.")
            staged.replace(output)
        finally:
            staged.unlink(missing_ok=True)
        return old_metadata["Version"], new_metadata["Version"]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Replace the original TG WS Proxy wheel in the Zapret + TG payload.")
    parser.add_argument("payload", type=Path)
    parser.add_argument("wheel", type=Path)
    parser.add_argument("output", type=Path)
    options = parser.parse_args()
    before, after = repack(options.payload, options.wheel, options.output)
    print(f"Embedded TG WS Proxy: {before} -> {after}")
