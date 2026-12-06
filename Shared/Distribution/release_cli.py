"""Shared terminal prompts and release metadata checks."""
import re
import subprocess
import sys
from pathlib import Path


class ReleaseError(Exception):
    pass


def run(args, **kwargs):
    return subprocess.run([str(arg) for arg in args], check=True, **kwargs)


def output(args, **kwargs):
    return run(args, stdout=subprocess.PIPE, text=True, **kwargs).stdout.strip()


def menu(label, options, default=0):
    if not options:
        raise ReleaseError(f"{label}没有可选项。")
    print(label, file=sys.stderr)
    for i, (_, description) in enumerate(options, 1):
        print(f"  {i}. {description}", file=sys.stderr)
    while True:
        value = input(f"选择 [{default + 1}] ").strip()
        if not value:
            return options[default][0]
        if value.isdigit() and 1 <= int(value) <= len(options):
            return options[int(value) - 1][0]


def prompt(label, default=None):
    suffix = f" [{default}]" if default else ""
    value = input(f"{label}{suffix} ").strip() or default
    if not value:
        raise ReleaseError(f"缺少{label}。")
    return value


def can_prompt(args):
    return not args.non_interactive and sys.stdin.isatty() and sys.stdout.isatty()


def add_common_args(parser):
    parser.add_argument("--version", help="三段应用版本，例如 0.1.0")
    parser.add_argument("--build", help="正整数构建号")
    parser.add_argument("--non-interactive", action="store_true", help="只使用参数和默认值，缺少必填参数时退出")


def validate_version_args(args):
    if args.version is not None and not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", args.version):
        raise ReleaseError("--version 必须为三段数字。")
    if args.build is not None and not re.fullmatch(r"[1-9][0-9]*", args.build):
        raise ReleaseError("--build 必须为正整数。")


def release_version(args, platform, interactive, default_version, legacy=None):
    args.version = args.version or (prompt("版本", default_version) if interactive else default_version)
    if not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+", args.version):
        raise ReleaseError("--version 必须为三段数字。")
    if not args.build:
        roots = [platform / "Artifacts"]
        if legacy:
            roots.append(legacy)
        previous = [int(path.name) for root in roots for path in root.glob("*/*")
                    if path.is_dir() and re.fullmatch(r"[0-9]+", path.name)]
        default = str(max(previous, default=0) + 1)
        args.build = prompt("构建号", default) if interactive else default
    if not re.fullmatch(r"[1-9][0-9]*", args.build):
        raise ReleaseError("--build 必须为正整数。")


def main_entry(main):
    try:
        main()
    except (ReleaseError, FileNotFoundError, OSError, ValueError, subprocess.CalledProcessError) as error:
        sys.exit(f"错误：{error}")
    except (EOFError, KeyboardInterrupt):
        sys.exit("已取消。")
