import argparse
import ast
import csv
import hashlib
import json
import os
import re
import shutil
import stat
import subprocess
import sys
import tempfile
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path, PurePosixPath
from uuid import uuid4
from zipfile import ZIP_DEFLATED, BadZipFile, ZipFile

BUILDER = Path(__file__).resolve().parent
PROJECT = BUILDER.parent
sys.path.insert(0, str(PROJECT / "tools"))

from update_proxy_payload import SITE_PACKAGES, distribution, repack
from pip._vendor.packaging.version import Version

MAX_ARCHIVE_BYTES = 1024 ** 3
WINDOWS_DEVICES = re.compile(r"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)", re.I)
SERVICE_VERSION = re.compile(r'^\s*set\s+"LOCAL_VERSION=([^"]+)"\s*$', re.I | re.M)
VERSION_TEXT = re.compile(r"v?\d+(?:\.\d+){1,3}(?:[-.][A-Za-z0-9.]+)?", re.I)


@dataclass(frozen=True)
class Archive:
    path: Path
    role: str
    root: str
    version: str


def note(message):
    print(message, flush=True)


def validate_members(archive):
    seen = set()
    size = 0
    for item in archive.infolist():
        name = item.orig_filename.rstrip("/")
        parts = name.split("/")
        if any(
            part in {"", ".", ".."} or part.endswith((" ", "."))
            or re.search(r'[\\:<>"|?*\x00-\x1f]', part) or WINDOWS_DEVICES.match(part)
            for part in parts
        ):
            raise ValueError(f"Недопустимый путь в архиве: {name}")
        mode = stat.S_IFMT(item.external_attr >> 16)
        if mode not in (0, stat.S_IFREG, stat.S_IFDIR) or item.flag_bits & 1:
            raise ValueError(f"Ссылка, специальный файл или зашифрованная запись в ZIP: {name}")
        key = name.casefold()
        if key in seen:
            raise ValueError(f"Повторяющийся путь в ZIP: {name}")
        seen.add(key)
        size += item.file_size
        if size > MAX_ARCHIVE_BYTES:
            raise ValueError("Размер файлов внутри ZIP превышает 1 ГБ.")


def find_input(path):
    with ZipFile(path) as archive:
        files = {item.filename: item for item in archive.infolist() if not item.is_dir()}
        proxy_roots = [name[:-len("pyproject.toml")] for name in files
                       if name == "pyproject.toml" or name.endswith("/pyproject.toml")]
        proxy_roots = [root for root in proxy_roots if root + "proxy/__init__.py" in files
                       and root + "utils/tray_common.py" in files and root + "ui/settings.py" in files]
        engine_roots = [name[:-len("service.bat")] for name in files
                        if name == "service.bat" or name.endswith("/service.bat")]
        engine_roots = [root for root in engine_roots if
                        (root + "bin/winws2.exe" in files or root + "bin/winws.exe" in files)
                        and root + "general.bat" in files]
        if not (proxy_roots or engine_roots):
            return None
        if len(proxy_roots) + len(engine_roots) != 1:
            raise ValueError("В ZIP найдено несколько комплектов проекта.")
        validate_members(archive)
        if proxy_roots:
            role = "TG WS Proxy"
            root = proxy_roots[0]
            module = ast.parse(archive.read(root + "proxy/__init__.py"))
            version = None
            for node in module.body:
                if isinstance(node, ast.Assign) and any(
                    isinstance(target, ast.Name) and target.id == "__version__" for target in node.targets
                ) and isinstance(node.value, ast.Constant):
                    version = node.value.value
                    break
        else:
            role = "Zapret"
            root = engine_roots[0]
            if root.count("/") > 1:
                raise ValueError("Папка Zapret должна быть в корне ZIP или на один уровень ниже.")
            match = SERVICE_VERSION.search(archive.read(root + "service.bat").decode("utf-8-sig"))
            version = match.group(1).strip() if match else None
        if not isinstance(version, str) or not VERSION_TEXT.fullmatch(version):
            raise ValueError(f"Не удалось определить версию {role}.")
        Version(version)
        return Archive(path, role, root, version)


def choose_inputs(directory):
    choices = {"TG WS Proxy": [], "Zapret": []}
    for path in sorted(directory.iterdir(), key=lambda entry: entry.name.casefold()):
        if not path.is_file() or path.suffix.casefold() != ".zip":
            continue
        try:
            candidate = find_input(path)
        except (BadZipFile, UnicodeError, SyntaxError, ValueError, OSError) as exc:
            raise ValueError(f"{path.name}: {exc}") from exc
        if candidate:
            choices[candidate.role].append(candidate)
    missing = [role for role, files in choices.items() if not files]
    if missing:
        raise ValueError("Добавьте во «Входящие» ZIP для " + " и ".join(missing) + ".")
    return tuple(
        max(files, key=lambda archive: (Version(archive.version), archive.path.stat().st_mtime_ns, archive.path.name.casefold()))
        for files in choices.values()
    )


def unpack_source(archive, target):
    with ZipFile(archive.path) as source:
        for item in source.infolist():
            if item.is_dir() or not item.filename.startswith(archive.root):
                continue
            relative = PurePosixPath(item.filename[len(archive.root):])
            output = target.joinpath(*relative.parts)
            output.parent.mkdir(parents=True, exist_ok=True)
            with source.open(item) as incoming, output.open("xb") as file:
                shutil.copyfileobj(incoming, file)


def run(*arguments, **kwargs):
    subprocess.run([str(value) for value in arguments], check=True, **kwargs)


def compile_helper(compiler, source, output):
    run(compiler, "/nologo", "/utf8output", "/platform:x64", "/target:exe", "/codepage:65001",
        "/reference:System.Web.Extensions.dll", f"/out:{output}", source)


def replace_environment(base, wheel, output, scratch, compiler):
    note("Версии зависимостей изменились. Обновляю встроенную среду Python 3.12 для Windows x64…")
    interpreter = scratch / "python"
    dependencies = interpreter / "Lib" / "site-packages"
    pip = scratch / "pip"
    with ZipFile(base) as archive:
        previous_dist, _ = distribution(archive, SITE_PACKAGES)
        record = archive.read(previous_dist + "/RECORD").decode("utf-8").splitlines()
        previous_files = {SITE_PACKAGES + row[0] for row in csv.reader(record) if not row[0].startswith("../")}
        for item in archive.infolist():
            if item.filename not in previous_files and not item.filename.startswith(previous_dist + "/"):
                archive.extract(item, interpreter)
    executable = interpreter / "PythonHost.exe"
    compile_helper(compiler, BUILDER / "PythonHost.cs", executable)
    run(sys.executable, "-m", "pip", "--disable-pip-version-check", "--no-input", "--quiet",
        "download", "--only-binary=:all:", "--no-deps", "--python-version", "3.12", "--dest", pip, "pip")
    pip_wheel, = pip.glob("pip-*.whl")
    env = dict(os.environ, PYTHONHOME=str(interpreter), PYTHONPATH=str(pip_wheel), PYTHONNOUSERSITE="1")
    run(executable, "-c",
        "import os, sysconfig; assert os.path.samefile(sysconfig.get_path('purelib'), os.path.join(os.environ['PYTHONHOME'], 'Lib', 'site-packages'))",
        env=env)
    run(executable, "-m", "pip", "--isolated", "--disable-pip-version-check", "--no-input", "--quiet", "install",
        "--prefer-binary", "--no-compile", "--no-warn-script-location", wheel, env=env)
    with ZipFile(base) as before, ZipFile(output, "w", ZIP_DEFLATED, compresslevel=6) as result:
        for item in before.infolist():
            if not item.filename.startswith(SITE_PACKAGES):
                result.writestr(item, before.read(item), compresslevel=6)
        for file in sorted(dependencies.rglob("*")):
            relative = file.relative_to(dependencies)
            if file.is_file() and "__pycache__" not in relative.parts:
                result.write(file, SITE_PACKAGES + relative.as_posix())


def build_payload(base, wheel, output, scratch, compiler):
    with ZipFile(base) as old, ZipFile(wheel) as new:
        _, previous = distribution(old, SITE_PACKAGES)
        _, incoming = distribution(new, "")
    if sorted(previous.get_all("Requires-Dist", [])) == sorted(incoming.get_all("Requires-Dist", [])):
        note("Зависимости совпадают. Сохраняю рабочую встроенную среду Python.")
        repack(base, wheel, output)
    else:
        replace_environment(base, wheel, output, scratch, compiler)
    with ZipFile(output) as package:
        error = package.testzip()
        if error:
            raise ValueError(f"Повреждён файл встроенного пакета: {error}")
        _, version = distribution(package, SITE_PACKAGES)
    return version["Version"]


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def snapshot(selection, scratch, filename):
    copied = scratch / filename
    shutil.copyfile(selection.path, copied)
    candidate = find_input(copied)
    if not candidate or (candidate.role, candidate.version) != (selection.role, selection.version):
        raise ValueError(f"{selection.path.name} изменился во время сборки.")
    return candidate


def assemble(inbox, output):
    compiler = Path(os.environ["WINDIR"]) / r"Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    powershell = Path(os.environ["WINDIR"]) / r"System32\WindowsPowerShell\v1.0\powershell.exe"
    if not compiler.is_file():
        raise ValueError("Не найден 64-разрядный компилятор .NET Framework из Windows.")
    inbox.mkdir(parents=True, exist_ok=True)
    output.mkdir(parents=True, exist_ok=True)
    proxy, engine = choose_inputs(inbox)
    note(f"TG WS Proxy {proxy.version}: {proxy.path.name}")
    note(f"Zapret {engine.version}: {engine.path.name}")
    with tempfile.TemporaryDirectory(prefix="ztg-") as directory:
        scratch = Path(directory)
        proxy_zip = snapshot(proxy, scratch, "tg-source.zip")
        engine_zip = snapshot(engine, scratch, "zapret.zip")
        source = scratch / "tg"
        unpack_source(proxy_zip, source)
        note("Собираю пакет TG WS Proxy из исходников…")
        wheel_dir = scratch / "wheel"
        run(sys.executable, "-m", "pip", "--disable-pip-version-check", "--no-input", "--quiet", "wheel", "--no-deps",
            "--wheel-dir", wheel_dir, source)
        wheel, = wheel_dir.glob("tg_ws_proxy-*.whl")
        payload = scratch / "payload.zip"
        version = build_payload(PROJECT / "payload.zip", wheel, payload, scratch, compiler)
        if Version(version) != Version(proxy.version):
            raise ValueError("Версия собранного пакета TG WS Proxy отличается от исходников.")
        note("Компилирую Zapret + TG с обоими компонентами…")
        exe = scratch / "ZapretTG.exe"
        run(powershell, "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", PROJECT / "build.ps1",
            "-PayloadPath", payload, "-OutputPath", exe, "-ZapretZip", engine_zip.path,
            "-ZapretVersion", engine.version, "-Quiet")
        note("Проверяю установку Zapret, стратегии и запуск прокси в отдельной среде…")
        smoke = scratch / "BuildCheck.exe"
        compile_helper(compiler, BUILDER / "BuildCheck.cs", smoke)
        run(smoke, exe, engine.version, version, scratch / "check")

        stamp = datetime.now().strftime("%Y-%m-%d_%H-%M-%S")
        name = f"Zapret {engine.version} + TG {version} — {stamp} — {uuid4().hex[:6]}"
        with tempfile.TemporaryDirectory(prefix=".build-", dir=output) as publish_dir:
            pending = Path(publish_dir)
            shutil.copyfile(exe, pending / "ZapretTG.exe")
            details = {
                "zapret": engine.version,
                "telegram_ws_proxy": version,
                "inputs": {
                    proxy.path.name: sha256(proxy_zip.path),
                    engine.path.name: sha256(engine_zip.path),
                },
                "exe_sha256": sha256(pending / "ZapretTG.exe"),
            }
            (pending / "Состав.json").write_text(json.dumps(details, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
            result = pending.rename(output / name)
        note(f"OUTPUT:{result}")


def main():
    parser = argparse.ArgumentParser(description="Собрать Zapret + TG из двух ZIP.")
    parser.add_argument("--input-dir", type=Path, default=BUILDER / "Входящие")
    parser.add_argument("--output-dir", type=Path, default=BUILDER / "Сборки")
    args = parser.parse_args()
    try:
        assemble(args.input_dir.resolve(), args.output_dir.resolve())
        return 0
    except subprocess.CalledProcessError as exc:
        note(f"Сборка остановилась с кодом {exc.returncode}. Причина указана в строках выше.")
        return 1
    except (ValueError, OSError, subprocess.SubprocessError, BadZipFile) as exc:
        note(f"Ошибка сборки: {exc}")
        return 1


if __name__ == "__main__":
    sys.exit(main())
