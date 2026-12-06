"""Match installed Apple signing identities, provisioning profiles and devices."""
import datetime
import fnmatch
import hashlib
import os
import plistlib
import re
import ssl
import subprocess
from pathlib import Path


def probe(command, data=None):
    try:
        result = subprocess.run(command, input=data, capture_output=True, timeout=8)
        return result.stdout if not result.returncode else b""
    except (OSError, subprocess.TimeoutExpired):
        return b""


def identities():
    listing = probe(["security", "find-identity", "-v", "-p", "codesigning"]).decode(errors="replace")
    found = []
    for sha, name in re.findall(r'(?m)^\s*\d+\)\s+([0-9A-Fa-f]{40})\s+"([^"\n]+)"', listing):
        development = name.startswith(("Apple Development:", "iPhone Developer:"))
        if not development and not name.startswith(("Apple Distribution:", "iPhone Distribution:")):
            continue
        chain = probe(["security", "find-certificate", "-a", "-p", "-c", name])
        for pem in re.findall(rb"-----BEGIN CERTIFICATE-----.*?-----END CERTIFICATE-----", chain, re.S):
            if hashlib.sha1(ssl.PEM_cert_to_DER_cert(pem.decode())).hexdigest().upper() != sha.upper():
                continue
            subject = probe(["openssl", "x509", "-noout", "-subject", "-nameopt", "RFC2253"], pem).decode()
            team = re.search(r"(?:^|[, =])OU=([0-9A-Z]{10})(?:,|$)", subject.strip())
            if team:
                found.append((sha.upper(), name, team[1], development))
            break
    return found


def profiles():
    folders = ["Library/Developer/Xcode/UserData/Provisioning Profiles", "Library/MobileDevice/Provisioning Profiles"]
    found = {}
    now = datetime.datetime.now(datetime.timezone.utc).replace(tzinfo=None)
    for folder in folders:
        for path in (Path.home() / folder).glob("*.mobileprovision"):
            try:
                profile = plistlib.loads(probe(["security", "cms", "-D", "-i", path]))
            except (ValueError, plistlib.InvalidFileException):
                continue
            if profile.get("ExpirationDate", now) > now and profile.get("UUID") and profile.get("Name"):
                found[profile["UUID"]] = profile
    return list(found.values())


def teams(bundle_id, apple, found, certs):
    names = {}
    for profile in found:
        for team in profile.get("TeamIdentifier", []):
            names[team] = profile.get("TeamName", "")
    for _, _, team, _ in certs:
        names.setdefault(team, "")
    for folder in (apple / "Artifacts", apple.parent / "Artifacts"):
        for path in folder.glob("*/*/*.xcarchive/Info.plist"):
            try:
                with path.open("rb") as source:
                    info = plistlib.load(source).get("ApplicationProperties", {})
            except (ValueError, OSError, plistlib.InvalidFileException):
                continue
            if info.get("Team") and info.get("CFBundleIdentifier") == bundle_id:
                names.setdefault(info["Team"], "")
    if os.getenv("DEVELOPMENT_TEAM"):
        names.setdefault(os.environ["DEVELOPMENT_TEAM"], "")
    return [(team, (name + " " + team).strip()) for team, name in sorted(names.items())]


def eligible_profiles(all_profiles, team, bundle_id, certificate, method, device=None):
    found = []
    for item in all_profiles:
        if team not in item.get("TeamIdentifier", []) or item.get("IsXcodeManaged"):
            continue
        entitlements = item.get("Entitlements", {})
        pattern = entitlements.get("application-identifier", "").partition(".")[2]
        if not pattern or not fnmatch.fnmatchcase(bundle_id, pattern):
            continue
        fingerprints = {hashlib.sha1(blob).hexdigest().upper() for blob in item.get("DeveloperCertificates", [])}
        if certificate not in fingerprints:
            continue
        registered = item.get("ProvisionedDevices", [])
        development = bool(entitlements.get("get-task-allow"))
        if method == "app-store-connect" and (registered or development or item.get("ProvisionsAllDevices")):
            continue
        if method == "debugging" and not (registered and development):
            continue
        if method == "release-testing" and (not registered or development):
            continue
        if device and device.lower() not in {udid.lower() for udid in registered}:
            continue
        found.append(item)
    return found
