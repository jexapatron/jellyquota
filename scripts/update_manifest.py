"""Adds one release to manifest.json, the file Jellyfin reads as a plugin repository.

Run by the release workflow. Usage:
    update_manifest.py VERSION TARGET_ABI ZIP_PATH DOWNLOAD_URL OWNER
"""
import datetime
import hashlib
import json
import pathlib
import sys

version, target_abi, zip_path, url, owner = sys.argv[1:]
manifest = pathlib.Path("manifest.json")
plugins = json.loads(manifest.read_text())

if not plugins:
    plugins = [{
        # Must match the Id in Plugin.cs.
        "guid": "7c3f0b52-8d1e-4a6b-9f24-2b6a1d9e5c41",
        "name": "Usage Quota",
        "overview": "Daily per-user data limits for each library.",
        "description": "Counts the data each user streams or downloads and limits it per library per day.",
        "owner": owner,
        "category": "General",
        "versions": [],
    }]

release = {
    "version": version,
    "changelog": f"Release {version}",
    "targetAbi": target_abi,  # oldest server version this build runs on
    "sourceUrl": url,
    "checksum": hashlib.md5(pathlib.Path(zip_path).read_bytes()).hexdigest(),
    "timestamp": datetime.datetime.now(datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
}

# Newest first. Re-running a release replaces its old entry.
others = [v for v in plugins[0]["versions"] if v["version"] != version]
plugins[0]["versions"] = [release] + others
manifest.write_text(json.dumps(plugins, indent=2) + "\n")
