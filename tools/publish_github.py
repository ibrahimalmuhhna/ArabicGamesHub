"""Publish ArabicGamesHub catalog, metadata, and release ZIPs to GitHub."""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys

TOOLS_DIR = os.path.dirname(os.path.abspath(__file__))
HUB_ROOT = os.path.abspath(os.path.join(TOOLS_DIR, ".."))
sys.path.insert(0, TOOLS_DIR)
import register_game as rg


def find_gh() -> str:
    p = shutil.which("gh")
    if p:
        return p
    cand = r"C:\Program Files\GitHub CLI\gh.exe"
    if os.path.isfile(cand):
        return cand
    raise RuntimeError("GitHub CLI (gh) not found. Install via: winget install GitHub.cli")


def find_git() -> str:
    p = shutil.which("git")
    if p:
        return p
    cand = r"C:\Program Files\Git\cmd\git.exe"
    if os.path.isfile(cand):
        return cand
    raise RuntimeError("git not found.")


def run(cmd: list[str], cwd: str = HUB_ROOT, check: bool = True) -> subprocess.CompletedProcess:
    print("+", " ".join(cmd))
    return subprocess.run(cmd, cwd=cwd, check=check)


def embed_catalog_url_in_source(catalog_url: str) -> None:
    cs_path = os.path.join(HUB_ROOT, "src", "MainApp.cs")
    exe_path = os.path.join(HUB_ROOT, "ArabicGamesHub.exe")
    txt = open(cs_path, "r", encoding="utf-8").read()
    new_txt, n = re.subn(
        r'private const string EmbeddedCatalogUrl = "[^"]*";',
        f'private const string EmbeddedCatalogUrl = "{catalog_url}";',
        txt,
        count=1,
    )
    need_build = not os.path.isfile(exe_path) or os.path.getmtime(cs_path) > os.path.getmtime(exe_path)
    if n == 1 and new_txt != txt:
        open(cs_path, "w", encoding="utf-8").write(new_txt)
        need_build = True
    if need_build:
        run(["powershell", "-ExecutionPolicy", "Bypass", "-File", os.path.join(HUB_ROOT, "src", "build.ps1")])


def main() -> None:
    ap = argparse.ArgumentParser(description="Sync ArabicGamesHub packs and releases to GitHub.")
    ap.add_argument("--repo", default="", help="GitHub OWNER/REPO, e.g. myuser/ArabicGamesHub")
    ap.add_argument("--branch", default="main")
    ap.add_argument("--private", action="store_true", help="Create private repo if creating new")
    args = ap.parse_args()

    cfg = rg.load_hub_config()
    repo = (args.repo or cfg.get("github_repo", "")).strip().strip("/")
    branch = (args.branch or cfg.get("branch", "main")).strip() or "main"
    if not repo or "/" not in repo:
        raise SystemExit("Specify --repo OWNER/REPO (or set github_repo in hub_config.json).")

    gh = find_gh()
    git = find_git()

    st = subprocess.run([gh, "auth", "status"], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if st.returncode != 0:
        print(st.stdout)
        raise SystemExit("Not signed in to GitHub CLI. Run: gh auth login --web")

    catalog_url = f"https://raw.githubusercontent.com/{repo}/{branch}/catalog.json"
    new_cfg = {
        "github_repo": repo,
        "branch": branch,
        "catalog_url": catalog_url,
        "auto_sync_on_startup": True,
    }
    json.dump(new_cfg, open(rg.CONFIG_PATH, "w", encoding="utf-8"), ensure_ascii=False, indent=2)

    embed_catalog_url_in_source(catalog_url)
    packs = rg.sync_registry(repo, branch)
    print(f"Prepared catalog.json for {repo} ({len(packs)} game(s)).")

    # Initialize git if needed
    if not os.path.isdir(os.path.join(HUB_ROOT, ".git")):
        run([git, "init", "-b", branch])
        # Configure safe repo-local git author if global unset
        name_chk = subprocess.run([git, "config", "user.name"], cwd=HUB_ROOT, stdout=subprocess.PIPE, text=True)
        if not name_chk.stdout.strip():
            gh_user = subprocess.check_output([gh, "api", "user", "-q", ".login"], text=True).strip()
            run([git, "config", "user.name", gh_user])
            run([git, "config", "user.email", f"{gh_user}@users.noreply.github.com"])

    # Ensure remote / repository exists
    chk_repo = subprocess.run([gh, "repo", "view", repo], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if chk_repo.returncode != 0:
        vis = "--private" if args.private else "--public"
        run([gh, "repo", "create", repo, vis, "--description", "Arabic Games Hub - PC Game Arabizations & Auto Installer"])

    remote_url = f"https://github.com/{repo}.git"
    rem = subprocess.run([git, "remote", "get-url", "origin"], cwd=HUB_ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if rem.returncode != 0:
        run([git, "remote", "add", "origin", remote_url])
    elif rem.stdout.decode().strip() != remote_url:
        run([git, "remote", "set-url", "origin", remote_url])

    # Wire gh credential helper locally so git push works seamlessly
    run([gh, "auth", "setup-git"])

    run([git, "add", "-A"])
    diff_chk = subprocess.run([git, "diff", "--cached", "--quiet"], cwd=HUB_ROOT)
    if diff_chk.returncode != 0:
        run([git, "commit", "-m", f"Update Arabization catalog ({len(packs)} games)"])
    if subprocess.run([git, "ls-remote", "--exit-code", "--heads", "origin", branch], cwd=HUB_ROOT, stdout=subprocess.PIPE, stderr=subprocess.PIPE).returncode == 0:
        run([git, "pull", "--rebase", "origin", branch])
    run([git, "push", "-u", "origin", branch])

    # Upload each game's payload.zip to release tag pack-<id> (supports up to 2 GB per pack)
    cat = json.load(open(rg.CATALOG_PATH, encoding="utf-8"))
    for g in cat.get("games", []):
        gid = g["id"]
        tag = f"pack-{gid}"
        zp = os.path.join(rg.PACKS_DIR, gid, g.get("payload_zip", "payload.zip"))
        if not os.path.isfile(zp):
            continue
        notes = f"{g.get('name_en', gid)} v{g.get('version', '1.0.0')} | SHA256: {g.get('payload_zip_sha256', '')}"
        rel_chk = subprocess.run([gh, "release", "view", tag, "--repo", repo], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        if rel_chk.returncode != 0:
            run([gh, "release", "create", tag, zp, "--repo", repo, "--title", f"{g.get('name_en', gid)} Arabic Pack", "--notes", notes])
        else:
            # Skip re-uploading if release body already matches exact SHA-256
            body_out = subprocess.check_output([gh, "release", "view", tag, "--repo", repo, "--json", "body", "-q", ".body"], text=True).strip()
            sha = g.get("payload_zip_sha256", "")
            if sha and sha in body_out:
                print(f"Release {tag} already up-to-date (SHA256 match), skipping upload.")
            else:
                run([gh, "release", "upload", tag, zp, "--repo", repo, "--clobber"])
                run([gh, "release", "edit", tag, "--repo", repo, "--notes", notes])

    # Upload standalone ArabicGamesHub.exe + hub_config.json to hub-latest release
    exe_p = os.path.join(HUB_ROOT, "ArabicGamesHub.exe")
    hub_tag = "hub-latest"
    hub_rel = subprocess.run([gh, "release", "view", hub_tag, "--repo", repo], stdout=subprocess.PIPE, stderr=subprocess.PIPE)
    if hub_rel.returncode != 0:
        run([gh, "release", "create", hub_tag, exe_p, rg.CONFIG_PATH, "--repo", repo, "--title", "ArabicGamesHub (Latest)", "--notes", "Standalone Arabic Games Installer & Auto-Updater", "--latest"])
    else:
        run([gh, "release", "upload", hub_tag, exe_p, rg.CONFIG_PATH, "--repo", repo, "--clobber"])
        run([gh, "release", "edit", hub_tag, "--repo", repo, "--latest"])

    print(f"\nPublished successfully -> https://github.com/{repo}")
    print(f"Users only need ArabicGamesHub.exe (from Releases -> hub-latest); all future games sync from {catalog_url} automatically!")


if __name__ == "__main__":
    main()
