"""Auto-register and package an Arabized PC game into ArabicGamesHub."""
import argparse
import datetime
import hashlib
import json
import os
import shutil
import sys
import tempfile
import zipfile

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
if TOOLS_DIR not in sys.path:
    sys.path.insert(0, TOOLS_DIR)
import adp_tool

HUB_ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
PACKS_DIR = os.path.join(HUB_ROOT, "packs")
REGISTRY_PATH = os.path.join(HUB_ROOT, "registry.json")
CATALOG_PATH = os.path.join(HUB_ROOT, "catalog.json")
CONFIG_PATH = os.path.join(HUB_ROOT, "hub_config.json")


def sha256_file(path: str) -> str:
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while True:
            chunk = f.read(1024 * 1024)
            if not chunk:
                break
            h.update(chunk)
    return h.hexdigest()


def collect_entries(game_dir: str, entries: list[str]) -> list[tuple[str, str]]:
    """Expand relative files and directories inside game_dir into (rel_posix, abs_path) pairs."""
    out: dict[str, str] = {}
    root = os.path.abspath(game_dir)
    for rel in entries:
        rel_clean = rel.strip().strip("\\/").replace("/", os.sep)
        full = os.path.abspath(os.path.join(root, rel_clean))
        if not full.startswith(root + os.sep) and full != root:
            raise ValueError(f"Entry escapes game directory: {rel}")
        if not os.path.exists(full):
            raise FileNotFoundError(f"Missing Arabized source entry: {full}")
        if os.path.isfile(full):
            r = os.path.relpath(full, root).replace("\\", "/")
            out[r] = full
        else:
            for rdir, _, fnames in os.walk(full):
                for fn in sorted(fnames):
                    ap = os.path.join(rdir, fn)
                    r = os.path.relpath(ap, root).replace("\\", "/")
                    out[r] = ap
    return sorted(out.items())


def load_hub_config() -> dict:
    if os.path.isfile(CONFIG_PATH):
        try:
            return json.load(open(CONFIG_PATH, encoding="utf-8"))
        except Exception:
            pass
    return {"github_repo": "", "branch": "main", "catalog_url": "", "auto_sync_on_startup": True}


def sync_registry(github_repo: str = "", branch: str = "") -> list[dict]:
    """Rebuild registry.json and catalog.json from all packs/*/pack.json subdirectories."""
    os.makedirs(PACKS_DIR, exist_ok=True)
    cfg = load_hub_config()
    repo = (github_repo or cfg.get("github_repo", "")).strip().strip("/")
    br = (branch or cfg.get("branch", "main")).strip() or "main"

    packs = []
    catalog_games = []
    for name in sorted(os.listdir(PACKS_DIR)):
        pj = os.path.join(PACKS_DIR, name, "pack.json")
        if os.path.isfile(pj):
            data = json.load(open(pj, encoding="utf-8"))
            zp = os.path.join(PACKS_DIR, name, data.get("payload_zip", "payload.zip"))
            if os.path.isfile(zp) and not data.get("payload_zip_sha256"):
                data["payload_zip_sha256"] = sha256_file(zp)
                data["payload_zip_bytes"] = os.path.getsize(zp)
                json.dump(data, open(pj, "w", encoding="utf-8"), ensure_ascii=False, indent=2)

            packs.append({
                "id": data["id"],
                "name_ar": data.get("name_ar", data["id"]),
                "name_en": data.get("name_en", data["id"]),
                "version": data.get("version", "1.0.0"),
                "steam_appid": data.get("steam_appid", ""),
                "pack_dir": name,
                "total_files": data.get("total_files", 0),
                "total_bytes": data.get("total_bytes", 0),
                "added_at": data.get("added_at", ""),
            })

            entry = dict(data)
            if repo:
                tag = f"pack-{data['id']}"
                entry["payload_url"] = f"https://github.com/{repo}/releases/download/{tag}/payload.zip"
                entry["pack_url"] = f"https://raw.githubusercontent.com/{repo}/{br}/packs/{name}/pack.json"
                if data.get("cover"):
                    entry["cover_url"] = f"https://raw.githubusercontent.com/{repo}/{br}/packs/{name}/{data['cover']}"
            catalog_games.append(entry)

    now_iso = datetime.datetime.now().astimezone().isoformat(timespec="seconds")
    reg = {"hub_version": "1.1", "updated_at": now_iso, "games": packs}
    json.dump(reg, open(REGISTRY_PATH, "w", encoding="utf-8"), ensure_ascii=False, indent=2)

    cat = {
        "hub_version": "1.1",
        "github_repo": repo,
        "branch": br,
        "updated_at": now_iso,
        "games": catalog_games,
    }
    json.dump(cat, open(CATALOG_PATH, "w", encoding="utf-8"), ensure_ascii=False, indent=2)
    return packs


def register_pack(args: argparse.Namespace) -> None:
    pack_dir = os.path.join(PACKS_DIR, args.id)
    os.makedirs(pack_dir, exist_ok=True)

    pairs = collect_entries(args.game_dir, args.entries)
    if not pairs:
        raise RuntimeError("No files found to package!")

    delta_root = os.path.abspath(args.delta_from) if getattr(args, "delta_from", "") else ""
    zip_path = os.path.join(pack_dir, "payload.zip")
    files_meta = []
    total_bytes = 0
    # Use ZIP_DEFLATED level 6 cleanly (fast + good compression even for text/mods/uncompressed UE4 paks)
    with tempfile.TemporaryDirectory() as tmp_d, zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
        for rel_posix, abs_p in pairs:
            sz = os.path.getsize(abs_p)
            total_bytes += sz
            files_meta.append({
                "rel": rel_posix.replace("/", "\\"),
                "size": sz,
                "sha256": sha256_file(abs_p),
            })

            used_delta = False
            if delta_root and sz >= 1024 * 1024:
                c1 = os.path.join(delta_root, rel_posix.replace("/", os.sep))
                c2 = os.path.join(delta_root, os.path.basename(abs_p))
                orig_p = c1 if os.path.isfile(c1) else (c2 if os.path.isfile(c2) else "")
                if orig_p and os.path.isfile(orig_p):
                    adp_p = os.path.join(tmp_d, os.path.basename(abs_p) + ".adp")
                    lit_b, cpy_b = adp_tool.build_delta(orig_p, abs_p, adp_p)
                    if os.path.getsize(adp_p) < sz * 0.85:
                        zf.write(adp_p, arcname=rel_posix + ".adp")
                        used_delta = True
                        print(f"  [delta] {rel_posix}: {sz:,} B -> {os.path.getsize(adp_p):,} B adp (lit={lit_b:,}, copy={cpy_b:,})")
            if not used_delta:
                zf.write(abs_p, arcname=rel_posix)

    cover_name = ""
    if args.cover and os.path.isfile(args.cover):
        ext = os.path.splitext(args.cover)[1].lower() or ".png"
        cover_name = "cover" + ext
        shutil.copy2(args.cover, os.path.join(pack_dir, cover_name))

    pack_json = {
        "id": args.id,
        "name_ar": args.name_ar,
        "name_en": args.name_en,
        "version": args.version,
        "engine": args.engine,
        "steam_appid": args.steam_appid or "",
        "default_path": os.path.abspath(args.game_dir),
        "launch_exe": args.launch_exe or "",
        "steam_direct": bool(args.steam_direct),
        "steam_launch_hint": args.steam_launch_hint or "",
        "summary_ar": args.summary_ar,
        "payload_zip": "payload.zip",
        "payload_zip_bytes": os.path.getsize(zip_path),
        "payload_zip_sha256": sha256_file(zip_path),
        "cover": cover_name,
        "added_at": datetime.datetime.now().astimezone().isoformat(timespec="seconds"),
        "total_files": len(files_meta),
        "total_bytes": total_bytes,
        "files": files_meta,
    }
    json.dump(pack_json, open(os.path.join(pack_dir, "pack.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=2)
    packs = sync_registry()
    print(f"Registered '{args.name_en}' ({args.id}): {len(files_meta)} files ({total_bytes:,} B -> {os.path.getsize(zip_path):,} B zip).")
    print(f"Registry now holds {len(packs)} game(s) -> {REGISTRY_PATH}")


def main() -> None:
    p = argparse.ArgumentParser(description="Package and register an Arabized game into ArabicGamesHub.")
    sub = p.add_subparsers(dest="cmd", required=True)

    reg = sub.add_parser("add", help="Package and register a game pack")
    reg.add_argument("--id", required=True, help="Slug ID, e.g. stardew-valley")
    reg.add_argument("--name-ar", required=True, help="Arabic display title")
    reg.add_argument("--name-en", required=True, help="English display title")
    reg.add_argument("--game-dir", required=True, help="Source installed game root containing the Arabized files")
    reg.add_argument("--entry", dest="entries", action="append", required=True, help="Relative file or folder under game-dir (repeatable)")
    reg.add_argument("--version", default="1.0.0")
    reg.add_argument("--engine", default="Custom")
    reg.add_argument("--steam-appid", default="")
    reg.add_argument("--launch-exe", default="", help="Relative exe inside game-dir, e.g. KZ.exe or StardewModdingAPI.exe")
    reg.add_argument("--steam-direct", action="store_true", help="True if Steam Play button loads the Arabization automatically")
    reg.add_argument("--steam-launch-hint", default="", help="Optional instructions or Steam Launch Options template ({DIR} replaced by game path)")
    reg.add_argument("--summary-ar", required=True, help="Concise Arabic summary of what is Arabized")
    reg.add_argument("--cover", default="", help="Optional path to cover PNG/JPG")
    reg.add_argument("--delta-from", default="", help="Optional vanilla backup folder to pack .adp binary deltas instead of full multi-GB files")

    sub.add_parser("sync", help="Rescan packs/ and regenerate registry.json")

    args = p.parse_args()
    if args.cmd == "add":
        register_pack(args)
    elif args.cmd == "sync":
        packs = sync_registry()
        print(f"Synced {len(packs)} game(s) -> {REGISTRY_PATH}")


if __name__ == "__main__":
    main()
