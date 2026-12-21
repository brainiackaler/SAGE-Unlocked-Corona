"""Exercise the PR lifecycle using real local Git remotes and a stub GitHub API."""
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import check


def release(tag, preview=False, date="2026-01-01", draft=False):
    return dict(tag_name=tag, prerelease=preview, published_at=date, draft=draft)


class Selection(unittest.TestCase):
    def test_stable_and_preview_are_independent(self):
        versions = [release("v1.11-beta.2", True), release("v1.10"), release("v1.9.9"),
                    release("v1.12", draft=True), release("v1.11-beta.1", True, "2025-12-31")]
        self.assertEqual(list(check.updates({"tag": "v1.9.5"}, versions)),
                         [("v1.10", False), ("v1.11-beta.2", True)])

    def test_promotion_even_if_preview_was_merged(self):
        old = {"tag": "v1.9.6", "prerelease": True}
        self.assertEqual(list(check.updates(old, [release("v1.9.6")])), [("v1.9.6", False)])
        self.assertEqual(list(check.updates(old, [release("v1.9.6", True)])), [])

    def test_ignore_stale_unpublished_and_invalid_tags(self):
        versions = [release("v1.9.5"), release("v1.8", True), release("v1.10.0", draft=True),
                    release("../bad"), release("v1.10.0\n"), release("v1.11..1")]
        self.assertEqual(list(check.updates({"tag": "v1.9.5"}, versions)), [])
        self.assertEqual(list(check.updates({"tag": "v1.9.5"}, [])), [])


class LocalReview(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.addCleanup(os.chdir, Path.cwd())
        os.chdir(root)
        self.enterContext(patch.dict(os.environ, GIT_CONFIG_COUNT="0", GIT_CONFIG_GLOBAL=os.devnull,
                                     GIT_CONFIG_NOSYSTEM="1", GIT_TERMINAL_PROMPT="0"))
        self.enterContext(patch.object(check, "URL", (root / "remote").as_posix()))
        self.remote = check.URL + ".git"
        git = check.git
        git("init", "--bare", "-q", "-b", "main", self.remote)
        git("init", "-q", "-b", "main", "source")
        os.chdir("source")
        git("config", "core.autocrlf", "false")
        git("config", "user.name", "test")
        git("config", "user.email", "test@example.invalid")
        git("remote", "add", "origin", self.remote)
        self.old = self.commit({"src/Unlocker.cs": "old core", "dll/old.c": "old",
                                "README.md": "old info", "docs/test.md": "base docs"})
        self.new = self.commit({"src/Unlocker.cs": "new upstream", "dll/old.c": None,
                                "README.md": "new info", "docs/test.md": "new docs"})
        git("tag", "v1.9.6")
        git("push", "-q", "origin", "refs/tags/v1.9.6")
        git("switch", "-q", "-C", "main", self.old)
        self.base = self.commit({"src/Unlocker.cs": "local backport", "README.md": "player info",
                                 "README.upstream.md": "old info", "corona/AutoZoom.cs": "local",
                                 check.PIN: json.dumps({"tag": "v1.9.5", "commit": self.old})})
        git("push", "-q", "origin", "main")
        self.api = self.enterContext(patch.object(check, "api"))
        self.url = "https://example.invalid/pr/1"

    def commit(self, changes):
        for name, value in changes.items():
            path = Path(name)
            if value is None:
                path.unlink()
            else:
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(value.encode())
        check.git("add", "-A")
        check.git("commit", "-qm", "fixture")
        return check.rev("HEAD")

    def test_preview_then_stable_with_same_tag(self):
        for preview, channel in ((True, "preview"), (False, "stable")):
            self.api.side_effect = [[release("v1.9.6", preview)], [], {"html_url": self.url}]
            self.assertEqual(check.check(True), self.url)
            args = self.api.call_args.args
            branch = "upstream/" + channel + "/v1.9.6"
            self.assertIn("draft=" + str(preview).lower(), args)
            self.assertIn("base=main", args)
            self.assertIn("head=" + branch, args)
            head = "origin/" + branch
            self.assertEqual(check.rev(head + "^"), self.base)
            files = check.files(head)
            self.assertEqual(files["src/Unlocker.cs"], check.files(self.new)["src/Unlocker.cs"])
            self.assertNotIn("dll/old.c", files)
            self.assertEqual(check.git("show", head + ":README.md"), b"player info")
            self.assertEqual(check.git("show", head + ":README.upstream.md"), b"new info")
            self.assertEqual(check.git("show", head + ":corona/AutoZoom.cs"), b"local")
            pin = json.loads(check.git("show", head + ":" + check.PIN))
            self.assertEqual(pin.get("prerelease", False), preview)
            self.assertEqual(pin["commit"], self.new)
        self.assertEqual(check.rev("HEAD"), self.base)
        self.assertEqual(check.rev("origin/main"), self.base)
        self.assertEqual(check.git("status", "--porcelain"), b"")

    def test_keep_custom_paths_and_manual_document_conflicts(self):
        check.git("switch", "--detach", "-q", self.new)
        changed = self.commit({"corona/AutoZoom.cs": "foreign", ".github/workflows/run.yml": "skip",
                               "docs/test.md": "different docs"})
        tree, review = check.candidate(self.base, {"tag": "v1.9.5", "commit": self.old},
                                       {"tag": "v1.9.6", "commit": changed})
        self.assertIn("corona/AutoZoom.cs", review)
        self.assertIn(".github/workflows/run.yml", review)
        self.assertNotIn(".github/workflows/run.yml", check.files(tree))
        self.assertEqual(check.git("show", tree + ":corona/AutoZoom.cs"), b"local")
        check.git("switch", "--detach", "-q", self.base)
        base = self.commit({"docs/test.md": "custom docs"})
        tree, review = check.candidate(base, {"tag": "v1.9.5", "commit": self.old},
                                       {"tag": "v1.9.6", "commit": self.new})
        self.assertIn("docs/test.md", review)
        self.assertEqual(check.git("show", tree + ":docs/test.md"), b"custom docs")

    def test_dry_run_and_already_closed_pr_never_push(self):
        self.api.side_effect = [[release("v1.9.6", True)], []]
        self.assertIn("预览", check.check())
        self.api.side_effect = [[release("v1.9.6", True)], [{"html_url": self.url, "state": "closed"}]]
        self.assertIn(self.url, check.check(True))
        self.assertIn("state=all", self.api.call_args.args)
        self.assertEqual(check.git("ls-remote", "origin", "refs/heads/upstream/*"), b"")

    def test_retry_after_push_and_refuse_unrelated_branch(self):
        releases = [release("v1.9.6")]
        self.api.side_effect = [releases, [], ConnectionError()]
        with self.assertRaises(ConnectionError):
            check.check(True)
        branch = "origin/upstream/stable/v1.9.6"
        first = check.rev(branch)
        self.api.side_effect = [releases, [], {"html_url": self.url}]
        self.assertEqual(check.check(True), self.url)
        self.assertEqual(check.rev(branch), first)
        other = self.commit({"docs/other.md": "human edit"})
        check.git("push", "-q", "origin", "HEAD:refs/heads/upstream/preview/v1.9.6")
        check.git("switch", "--detach", "-q", self.base)
        self.api.side_effect = [[release("v1.9.6", True)], []]
        with self.assertRaisesRegex(RuntimeError, "overwrite"):
            check.check(True)
        self.assertEqual(check.rev("origin/upstream/preview/v1.9.6"), other)

    def test_stale_main_cannot_publish(self):
        self.commit({"README.md": "newer"})
        self.api.side_effect = [[release("v1.9.6")], []]
        with self.assertRaisesRegex(RuntimeError, "Base branch changed"):
            check.check(True)
        self.assertEqual(check.git("ls-remote", "origin", "refs/heads/upstream/*"), b"")

    def test_document_merge_preserves_independent_edits(self):
        core = b"a\nb\nc\nd\ne\nf\ng\nh\n"
        local = check.blob(b"custom\n" + core)
        remote = check.blob(core + b"upstream\n")
        with tempfile.TemporaryDirectory() as temp:
            result = check.merge_file(local, check.blob(core), remote, Path(temp))
        self.assertEqual(result, check.blob(b"custom\n" + core + b"upstream\n"))


if __name__ == "__main__":
    unittest.main()
