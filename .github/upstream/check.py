"""Propose upstream releases without checking out or executing their code."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile

UPSTREAM = "TheeHorse/SAGE-Unlocked"
REPO = "brainiackaler/SAGE-Unlocked-Corona"
URL = f"https://github.com/{UPSTREAM}"
PIN = ".github/upstream/version.json"
BASE = "main"


def git(*args, data=None, **env):
    return subprocess.run(["git", *args], input=data, stdout=subprocess.PIPE,
                          env={**os.environ, **env}, check=True).stdout


def rev(ref):
    return git("rev-parse", "--verify", ref).decode().strip()


def api(endpoint, *args):
    return json.loads(subprocess.check_output(["gh", "api", endpoint, *args]))


def version(tag):
    match = re.fullmatch(r"[vV]?([0-9]+(?:\.[0-9]+){1,3})(?:-[A-Za-z0-9]+(?:[.-][A-Za-z0-9]+)*)?", tag)
    if not match:
        raise ValueError("Unexpected release tag")
    parts = tuple(map(int, match[1].split(".")))
    return parts + (0,) * (4 - len(parts))


def updates(old, releases):
    """Select the latest stable and any newer preview, even for a reused tag."""
    current = version(old["tag"])
    latest = {}
    for release in releases:
        if release["draft"]:
            continue
        tag = release["tag_name"]
        try:
            number = version(tag)
        except ValueError:
            print("Ignoring an unsupported tag format.")
            continue
        preview = release["prerelease"]
        key = (number, release["published_at"], tag)
        if preview not in latest or key > latest[preview]:
            latest[preview] = key
    stable, preview = latest.get(False), latest.get(True)
    if stable:
        number, _, tag = stable
        if number > current or (number == current and old.get("prerelease")):
            yield tag, False
    if preview and (not stable or preview[0] > stable[0]):
        number, _, tag = preview
        if number > current or (number == current and old.get("prerelease") and tag != old["tag"]):
            yield tag, True


def blob(data):
    return "100644", git("hash-object", "-w", "--stdin", data=data).decode().strip()


def files(commit):
    result = {}
    for row in git("ls-tree", "-rz", commit).split(b"\0"):
        if row:
            meta, name = row.split(b"\t", 1)
            mode, _, sha = meta.decode().split()
            result[name.decode("utf-8", "surrogateescape")] = (mode, sha)
    return result


def upstream_files(pin):
    tree = files(pin["commit"])
    # Our top-level README is for players. Keep upstream's relative links usable.
    readme = tree.pop("README.md", None)
    if readme is not None:
        if readme[0] != "100644" or "README.upstream.md" in tree:
            raise ValueError("Unexpected upstream README layout")
        text = git("cat-file", "blob", readme[1])
        text = text.replace(b"](../../releases)", f"]({URL}/releases/tag/{pin['tag']})".encode())
        tree["README.upstream.md"] = blob(text.replace(b"](../../issues/", f"]({URL}/issues/".encode()))
    return tree


def merge_file(ours, old, new, root):
    if ours == old or ours == new:
        return new
    if None in (ours, old, new) or {ours[0], old[0], new[0]} != {"100644"}:
        return None
    paths = [root / name for name in ("local", "base", "upstream")]
    for path, item in zip(paths, (ours, old, new)):
        data = git("cat-file", "blob", item[1])
        if b"\0" in data:
            return None
        path.write_bytes(data)
    try:
        return blob(git("merge-file", "-p", *paths))
    except subprocess.CalledProcessError as exc:
        # git merge-file returns the number of conflicts, capped at 127.
        if 1 <= exc.returncode <= 127:
            return None
        raise


def candidate(base, old, new):
    """Write a proposed tree into a private index. Never execute upstream files."""
    before, after, local = upstream_files(old), upstream_files(new), files(base)
    review = []
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp)
        index = {"GIT_INDEX_FILE": str(root / "index")}
        git("read-tree", base, **index)
        for path in sorted(before.keys() | after.keys()):
            was, now, ours = before.get(path), after.get(path), local.get(path)
            # Source, loader and installer belong to upstream. Keep the RA3
            # extension and our release pipeline separate from those trees.
            upstream_owned = path.startswith(("src/", "dll/", "installer/"))
            if ours == now or (was == now and not upstream_owned):
                continue
            # Do not import automation, local packaging, symlinks or submodules.
            allowed = (upstream_owned or path.startswith("docs/")
                       or path in ("README.upstream.md", "build-from-source.bat"))
            if (not allowed or not re.fullmatch(r"[a-zA-Z0-9_+./ -]+", path)
                    or any(part.startswith(".") for part in path.split("/"))
                    or any(f and f[0] not in ("100644", "100755") for f in (was, now, ours))):
                review.append(path)
                continue
            if now is None and (ours == was or upstream_owned):
                git("update-index", "--force-remove", "--", path, **index)
                continue
            result = now if upstream_owned else merge_file(ours, was, now, root)
            if result is None:
                review.append(path)
                continue
            git("update-index", "--add", "--cacheinfo", *result, path, **index)
        pin = blob((json.dumps(new, indent=2) + "\n").encode())
        git("update-index", "--add", "--cacheinfo", *pin, PIN, **index)
        tree = git("write-tree", **index).decode().strip()
    return tree, review


def proposal(old, new, review):
    tag = new["tag"]
    body = [f"[SAGE Unlocked {tag}]({URL}/releases/tag/{tag}) · "
            f"[上游差异]({URL}/compare/{old['commit']}...{new['commit']})",
            "核心代码跟随上游，保留日冕扩展。请在原版和日冕下分别验证高帧率、"
            "自动视距、自动修理和电厂发光效果。其他 MOD 待验证。"]
    if new.get("prerelease"):
        body.append("这是上游测试版，仅供兼容性验证。正式版将另提 PR。")
    if review:
        body.append("以下文件保留了本仓库的版本，请对照上游逐项处理。")
        for path in review[:50]:
            safe = re.sub(r"[^a-zA-Z0-9_+./ -]", "?", path)[:240]
            body.append(f"- `{safe}`")
        if len(review) > 50:
            body.append(f"另有 {len(review) - 50} 个文件，详见上游差异。")
    return "\n\n".join(body)


def publish(base, branch, tree, title, body, draft):
    ref = "refs/heads/" + branch
    remote = git("ls-remote", "--heads", "origin", "refs/heads/" + BASE, ref).decode()
    heads = {line.split()[1]: line.split()[0] for line in remote.splitlines()}
    if heads.get("refs/heads/" + BASE) != base:
        raise RuntimeError("Base branch changed. Rerun on the current main commit.")
    if ref in heads:
        # A previous run may have pushed successfully before the API failed.
        git("fetch", "--no-tags", "origin", ref)
        if rev("FETCH_HEAD^{tree}") != tree or rev("FETCH_HEAD^") != base:
            raise RuntimeError("Existing branch differs. Refusing to overwrite it.")
    else:
        identity = ("-c", "user.name=github-actions[bot]", "-c",
                    "user.email=41898282+github-actions[bot]@users.noreply.github.com")
        commit = git(*identity, "commit-tree", tree, "-p", base, "-m", title).decode().strip()
        git("-c", "credential.helper=", "-c", "credential.helper=!gh auth git-credential",
            "push", "origin", f"{commit}:{ref}")
    pr = api(f"repos/{REPO}/pulls", "--method", "POST", "-f", f"base={BASE}",
             "-f", f"head={branch}", "-f", f"title={title}", "-f", f"body={body}",
             "-F", f"draft={str(draft).lower()}")
    return pr["html_url"]


def propose(base, old, tag, preview, write):
    channel = "preview" if preview else "stable"
    branch = f"upstream/{channel}/{tag}"
    prs = api(f"repos/{REPO}/pulls", "--method", "GET", "-f", "state=all",
              "-f", f"base={BASE}", "-f", f"head={REPO.split('/')[0]}:{branch}")
    if prs:
        return f"{tag} 已有 PR，跳过重复创建。{prs[0]['html_url']}"
    git("fetch", "--no-tags", "--no-recurse-submodules", URL + ".git", f"refs/tags/{tag}")
    new = {"tag": tag, "commit": rev("FETCH_HEAD^{commit}")}
    if preview:
        new["prerelease"] = True
    # The project can squash a review. The previous upstream SHA may then
    # be missing locally, and a stable release can diverge from its preview.
    if subprocess.run(["git", "cat-file", "-e", old["commit"] + "^{commit}"],
                      env=os.environ.copy(), stderr=subprocess.DEVNULL).returncode:
        git("fetch", "--no-tags", "--no-recurse-submodules", URL + ".git", old["commit"])
    fork = git("merge-base", old["commit"], new["commit"]).decode().strip()
    tree, review = candidate(base, old, new)
    title = ("测试版适配" if preview else "更新正式版") + f" · SAGE Unlocked {tag}"
    body = proposal(old, new, review)
    if fork != old["commit"]:
        body += "\n\n上游分支有分叉，请同时核对旧版本中未被采用的改动。"
    if not write:
        return f"[预览] {title}\n{body}"
    return publish(base, branch, tree, title, body, preview)


def check(write=False):
    base = rev("HEAD")
    old = json.loads(Path(PIN).read_text(encoding="utf-8"))
    if not re.fullmatch("[0-9a-f]{40}", old["commit"]):
        raise ValueError("Invalid pinned commit")
    releases = api(f"repos/{UPSTREAM}/releases?per_page=100")
    results = [propose(base, old, tag, preview, write)
               for tag, preview in updates(old, releases)]
    return "\n".join(results) or f"当前基线 {old['tag']}，无新版本。"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--publish", action="store_true")
    args = parser.parse_args()
    if args.publish and (os.getenv("GITHUB_REPOSITORY") != REPO
                         or os.getenv("GITHUB_REF") != "refs/heads/" + BASE
                         or os.getenv("GITHUB_EVENT_NAME") not in ("schedule", "workflow_dispatch")):
        parser.error("Only publish from the main repository's scheduled or manual run")
    result = check(args.publish)
    print(result)
    if summary := os.getenv("GITHUB_STEP_SUMMARY"):
        with open(summary, "a", encoding="utf-8") as stream:
            print(result, file=stream)
