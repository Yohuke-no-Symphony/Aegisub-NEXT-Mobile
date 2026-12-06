"""Load Android signing credentials from protected input or the macOS login keychain."""
import ctypes
import getpass
import os
import re
import secrets
import subprocess
import sys
import tempfile
from pathlib import Path

from release_cli import ReleaseError, output, run


def keychain_account(path, alias):
    return f"{path}#{alias}"


def keychain_password(service_name, account_name, interactive):
    if sys.platform != "darwin":
        return None
    security = ctypes.CDLL("/System/Library/Frameworks/Security.framework/Security")
    if not interactive:
        security.SecKeychainSetUserInteractionAllowed(False)
    find = security.SecKeychainFindGenericPassword
    find.argtypes = [ctypes.c_void_p, ctypes.c_uint32, ctypes.c_char_p, ctypes.c_uint32, ctypes.c_char_p,
                     ctypes.POINTER(ctypes.c_uint32), ctypes.POINTER(ctypes.c_void_p), ctypes.c_void_p]
    find.restype = ctypes.c_int32
    length, content = ctypes.c_uint32(), ctypes.c_void_p()
    service, account = service_name.encode(), account_name.encode()
    status = find(None, len(service), service, len(account), account, ctypes.byref(length), ctypes.byref(content), None)
    if status == -25300:
        return None
    if status in {-25308, -25293}:
        raise ReleaseError("钥匙串已锁定或未授权本程序读取。请解锁并允许访问，或指定 env:/file: 密码引用。")
    if status:
        raise ReleaseError(f"读取钥匙串失败（OSStatus {status}）。")
    try:
        return ctypes.string_at(content, length.value).decode()
    finally:
        security.SecKeychainItemFreeContent.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
        security.SecKeychainItemFreeContent(None, content)


def password(reference, account, interactive):
    kind, sep, identifier = reference.partition(":")
    if not sep or not identifier:
        raise ReleaseError("密码参数仅接受 keychain:服务名、env:变量名 或 file:密码文件。")
    if kind == "keychain":
        value = keychain_password(identifier, account, interactive)
    elif kind == "env" and re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", identifier):
        value = os.environ.get(identifier, "")
    elif kind == "file":
        with Path(identifier).expanduser().open() as source:
            value = source.readline().rstrip("\r\n")
    else:
        raise ReleaseError("无效的密码引用。")
    if not value:
        raise ReleaseError(f"{kind} 密码引用没有可用值。")
    return value


def store_keychain_password(service, account, value, interactive):
    if sys.platform != "darwin":
        raise ReleaseError("此系统无法使用 macOS 钥匙串，请指定 --store-pass env:变量 或 file:文件。")
    security = ctypes.CDLL("/System/Library/Frameworks/Security.framework/Security")
    if not interactive:
        security.SecKeychainSetUserInteractionAllowed(False)
    add = security.SecKeychainAddGenericPassword
    add.argtypes = [ctypes.c_void_p, ctypes.c_uint32, ctypes.c_char_p, ctypes.c_uint32, ctypes.c_char_p,
                    ctypes.c_uint32, ctypes.c_char_p, ctypes.c_void_p]
    add.restype = ctypes.c_int32
    service, account, data = service.encode(), account.encode(), value.encode()
    status = add(None, len(service), service, len(account), account, len(data), data, None)
    if status:
        raise ReleaseError(f"无法新建签名密码钥匙串条目（OSStatus {status}）。")


def private_aliases(path, store_value, keytool):
    env = dict(os.environ, AEGINEXT_STORE_SECRET=store_value)
    listing = output([keytool, "-J-Duser.language=en", "-J-Duser.country=US", "-list", "-v", "-keystore", path,
                      "-storepass:env", "AEGINEXT_STORE_SECRET"], env=env, stdin=subprocess.DEVNULL)
    aliases = []
    for entry in re.split(r"(?m)^Alias name: ", listing)[1:]:
        if re.search(r"(?m)^Entry type: PrivateKeyEntry\s*$", entry):
            aliases.append(entry.splitlines()[0])
    return aliases


def default_password(path, alias, service, interactive):
    for account in [str(path), keychain_account(path, alias or "aeginext")]:
        value = keychain_password(service, account, interactive)
        if value is not None:
            return value
    return None


def credentials(args, path, create, interactive, keytool):
    service = "org.aeginext.mobile.android.release"
    automatic = create and not args.store_pass
    if automatic:
        store_value = secrets.token_urlsafe(36)
    elif args.store_pass:
        store_value = password(args.store_pass, str(path), interactive)
    else:
        store_value = getattr(args, "cached_store_password", None) or default_password(path, args.alias, service, interactive)
        if not store_value and interactive:
            store_value = getpass.getpass("密钥库密码 ")
        if not store_value:
            raise ReleaseError("缺少 --store-pass env:变量名 或 file:路径，钥匙串未找到匹配凭据。")
    if not create:
        try:
            aliases = private_aliases(path, store_value, keytool)
        except subprocess.CalledProcessError as error:
            raise ReleaseError("--keystore 无法使用所选 --store-pass 打开。") from error
        if args.alias:
            matches = [alias for alias in aliases if alias.lower() == args.alias.lower()]
            if len(matches) != 1:
                raise ReleaseError(f"--key-alias {args.alias} 不属于该密钥库中的私钥条目。")
            args.alias = matches[0]
        elif len(aliases) == 1:
            args.alias = aliases[0]
        elif not aliases:
            raise ReleaseError("该密钥库没有私钥条目。")
        elif interactive:
            from release_cli import menu
            args.alias = menu("选择签名私钥别名", [(alias, alias) for alias in aliases])
        else:
            raise ReleaseError("缺少 --key-alias，可选私钥别名：" + "、".join(aliases))
    account = keychain_account(path, args.alias)
    if args.key_pass:
        key_value = password(args.key_pass, account, interactive)
    else:
        key_value = store_value
    if not create:
        probe = [keytool, "-certreq", "-keystore", path, "-alias", args.alias,
                 "-storepass:env", "AEGINEXT_STORE_SECRET", "-keypass:env", "AEGINEXT_KEY_SECRET"]
        env = dict(os.environ, AEGINEXT_STORE_SECRET=store_value, AEGINEXT_KEY_SECRET=key_value)
        result = subprocess.run(probe, env=env, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, stdin=subprocess.DEVNULL)
        if result.returncode:
            if args.key_pass:
                raise ReleaseError("--key-pass 无法解锁所选私钥。")
            if not interactive:
                raise ReleaseError("私钥密码与库密码不同，需要 --key-pass env:变量名 或 file:路径。")
            key_value = getpass.getpass("签名私钥密码 ")
    if create:
        path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
        if path.exists() or path.is_symlink():
            raise ReleaseError("新建密钥库不能覆盖已有路径。")
        env = dict(os.environ, AEGINEXT_STORE_SECRET=store_value, AEGINEXT_KEY_SECRET=key_value)
        with tempfile.TemporaryDirectory(prefix=".aeginext-signing-", dir=path.parent) as tmp:
            generated = Path(tmp) / "release.jks"
            run([keytool, "-genkeypair", "-storetype", "JKS", "-keystore", generated, "-alias", args.alias,
                 "-keyalg", "RSA", "-keysize", "3072", "-validity", "10000", "-dname", "CN=AegiNext Mobile",
                 "-storepass:env", "AEGINEXT_STORE_SECRET", "-keypass:env", "AEGINEXT_KEY_SECRET"], env=env,
                stdin=subprocess.DEVNULL)
            generated.chmod(0o600)
            # link() atomically refuses an existing path. Roll back this link if the keychain write fails.
            os.link(generated, path)
            try:
                if automatic:
                    store_keychain_password(service, str(path), store_value, interactive)
            except BaseException:
                if path.is_file() and os.path.samestat(path.stat(), generated.stat()):
                    path.unlink()
                raise
        print(f"发布密钥库已创建：{path}", flush=True)
    return store_value, key_value
