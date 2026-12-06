"""Interactive and unattended iOS distribution."""
import argparse
import json
import os
import plistlib
import re
import subprocess
import sys
from pathlib import Path

APPLE = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(APPLE.parent / "Shared" / "Distribution"))
from signing import eligible_profiles, identities, profiles, teams
from release_cli import ReleaseError, add_common_args, can_prompt, main_entry, menu, output, prompt, release_version, validate_version_args


def devices():
    rows = json.loads(output(["xcrun", "xcdevice", "list", "--timeout", "5"]))
    return [(row["identifier"], f'{row["name"]} · {row.get("operatingSystemVersion", "")} · {row["identifier"]}')
            for row in rows if row.get("available") and not row.get("simulator")
            and row.get("platform") == "com.apple.platform.iphoneos"]


def choose_or_enter(label, values):
    if values:
        selected = menu(label, values + [("", "手工输入")])
        if selected:
            return selected
    return prompt(label)


def main():
    parser = argparse.ArgumentParser(prog="release-ios.sh", description="AegiNext iOS 归档、真机安装、IPA 导出及 App Store Connect 上传")
    add_common_args(parser)
    parser.add_argument("--action", choices=["install", "export", "upload", "archive"])
    parser.add_argument("--archive", type=Path, help="使用现有 .xcarchive 执行后续操作")
    parser.add_argument("--team")
    parser.add_argument("--bundle-id")
    parser.add_argument("--signing", choices=["automatic", "manual"])
    parser.add_argument("--auto-sign", action="store_true", help="使用 Xcode 自动签名")
    parser.add_argument("--asc-key-path", type=Path)
    parser.add_argument("--asc-key-id")
    parser.add_argument("--asc-issuer-id")
    parser.add_argument("--certificate", help="手动归档签名证书名称或 SHA-1")
    parser.add_argument("--profile", help="已安装的归档描述文件名称或 UUID")
    parser.add_argument("--export-certificate")
    parser.add_argument("--export-profile")
    parser.add_argument("--ipa", choices=["debugging", "release-testing", "app-store-connect"])
    parser.add_argument("--device")
    parser.add_argument("--list-devices", action="store_true")
    parser.add_argument("--allow-provisioning-updates", action="store_true")
    renderer = parser.add_mutually_exclusive_group()
    renderer.add_argument("--system-renderer", action="store_true")
    renderer.add_argument("--shared-renderer", action="store_true")
    args = parser.parse_args()
    validate_version_args(args)
    if args.list_devices:
        for _, label in devices():
            print(label)
        return
    interactive = can_prompt(args)
    archive_info = {}
    if args.archive:
        args.archive = args.archive.expanduser().resolve(strict=True)
        with (args.archive / "Info.plist").open("rb") as src:
            archive_info = plistlib.load(src)["ApplicationProperties"]
        for key, field in [("CFBundleShortVersionString", "version"), ("CFBundleVersion", "build"),
                           ("CFBundleIdentifier", "bundle_id"), ("Team", "team")]:
            actual = archive_info.get(key)
            requested = getattr(args, field)
            if actual and requested and actual != requested:
                raise ReleaseError(f"指定归档的 {key} 与请求不符。")
            if actual:
                setattr(args, field, actual)
    config = (APPLE / "Config/Mobile.xcconfig").read_text()
    def setting(key):
        return re.search(rf"^{key}\s*=\s*(\S+)", config, re.MULTILINE).group(1)
    args.action = args.action or ("install" if args.device else "export" if args.ipa else None)
    if args.auto_sign:
        if args.signing == "manual" or args.certificate or args.profile:
            raise ReleaseError("--auto-sign 与手动签名参数冲突。")
        args.signing = "automatic"
    if args.certificate or args.profile:
        if args.signing == "automatic":
            raise ReleaseError("自动签名不能提供 --certificate 与 --profile。")
        args.signing = "manual"
    if args.action and args.action != "install" and args.device:
        raise ReleaseError("--device 只适用于安装操作。")
    asc = ["asc_key_path", "asc_key_id", "asc_issuer_id"]
    if any(getattr(args, field) for field in asc) and args.action != "upload":
        raise ReleaseError("App Store Connect API 密钥仅适用于 --action upload。")
    missing = []
    if not interactive:
        missing = [label for value, label in [(args.version, "--version"), (args.build, "--build"), (args.team, "--team"),
                                              (args.action, "--action"), (args.signing, "--auto-sign 或 --certificate")]
                   if not value]
        if args.signing == "manual" and not args.certificate:
            missing.append("--certificate")
        if args.signing == "manual" and not args.profile and (not args.team or not args.certificate):
            missing.append("--profile（如没有唯一匹配）")
        if args.action == "install" and not args.device:
            missing.append("--device")
    if any(getattr(args, field) for field in asc):
        for field in asc:
            if not getattr(args, field):
                if interactive:
                    setattr(args, field, prompt("--" + field.replace("_", "-")))
                else:
                    missing.append("--" + field.replace("_", "-"))
    if missing:
        raise ReleaseError("缺少参数：" + "、".join(missing))
    if args.asc_key_path:
        args.asc_key_path = Path(args.asc_key_path).expanduser().resolve(strict=True)
        if not args.asc_key_path.is_file():
            raise ReleaseError("--asc-key-path 必须指向签名密钥文件。")
    if not args.action:
        args.action = menu("发布操作", [("export", "导出本地 IPA"), ("install", "安装到真机"), ("upload", "上传 App Store Connect")])
    release_version(args, APPLE, interactive, setting("MARKETING_VERSION"), APPLE.parent / "Artifacts")
    args.bundle_id = args.bundle_id or setting("AEGINEXT_BUNDLE_IDENTIFIER")
    if not re.fullmatch(r"[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+", args.bundle_id):
        raise ReleaseError("--bundle-id 格式无效。")
    if args.action == "export" and not args.ipa and interactive:
        args.ipa = menu("IPA 分发类型", [("debugging", "开发安装"), ("release-testing", "注册设备分发"),
                                      ("app-store-connect", "App Store Connect 本地导出")])
    method = "app-store-connect" if args.action == "upload" else args.ipa or "debugging"
    if args.action == "install" and not args.device:
        args.device = choose_or_enter("目标设备 UDID", devices())
    need_signing_inputs = not args.team or args.signing != "automatic"
    certs, found = (identities(), profiles()) if need_signing_inputs else ([], [])
    if not args.team:
        args.team = choose_or_enter("开发者团队 Team ID", teams(args.bundle_id, APPLE, found, certs))
    if not re.fullmatch(r"[A-Z0-9]{10}", args.team):
        raise ReleaseError("--team 需要 10 位大写字母或数字。")
    eligible = [row for row in certs if row[2] == args.team and row[3] == (method == "debugging")]
    if interactive and not args.certificate and args.signing != "automatic":
        options = [] if args.signing == "manual" else [("automatic", "Xcode 自动签名")]
        options.extend((sha, f"{name} · {sha}") for sha, name, _, _ in eligible)
        selected = choose_or_enter("签名证书或 SHA-1", options)
        if selected == "automatic":
            args.signing = "automatic"
        else:
            args.certificate, args.signing = selected, "manual"
    if args.signing == "manual":
        matches = [row for row in eligible if row[0].lower() == args.certificate.lower() or row[1] == args.certificate]
        if len(matches) != 1:
            raise ReleaseError("--certificate 未唯一匹配所选团队和分发用途的本机签名身份，请指定名称或 SHA-1。")
        args.certificate = matches[0][0]
        matches = eligible_profiles(found, args.team, args.bundle_id, args.certificate, method, args.device)
        if args.profile:
            matches = [p for p in matches if args.profile in (p["UUID"], p["Name"])]
        if not matches:
            raise ReleaseError("--profile 未匹配团队、应用标识、证书、用途或目标设备。请安装对应描述文件。")
        if len(matches) == 1:
            args.profile = matches[0]["UUID"]
        elif interactive:
            args.profile = menu("描述文件", [(p["UUID"], f'{p["Name"]} · {p["UUID"]}') for p in matches])
        else:
            raise ReleaseError("需要 --profile；可选：" + "、".join(f'{p["Name"]} ({p["UUID"]})' for p in matches))
    cmd = [str(APPLE / "Distribution/archive.sh")]
    for field in ("action", "archive", "team", "bundle_id", "signing", "certificate", "profile",
                  "export_certificate", "export_profile", "ipa", "device", "version", "build", *asc):
        value = getattr(args, field)
        if value:
            cmd.extend(["--" + field.replace("_", "-"), str(value)])
    for field in ("allow_provisioning_updates", "system_renderer"):
        if getattr(args, field):
            cmd.append("--" + field.replace("_", "-"))
    os.execv(cmd[0], cmd)


if __name__ == "__main__":
    main_entry(main)
