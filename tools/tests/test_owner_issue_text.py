"""tools/owner-issue-text.py: 所有者以外の文章が1文字も出ないこと。"""
import importlib.util
import os
import unittest

_p = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "owner-issue-text.py")
_s = importlib.util.spec_from_file_location("owner_issue_text", _p)
mod = importlib.util.module_from_spec(_s)
_s.loader.exec_module(mod)

ME, OTHER = {"login": mod.OWNER}, {"login": "someone-else"}


def item(user, body, at="2026-01-01T00:00:00Z", **kw):
    return dict(user=user, body=body, created_at=at, submitted_at=at, title="題名", state="open", labels=[], **kw)


class OwnerIssueTextTests(unittest.TestCase):
    def fake(self, table):
        mod.api = lambda path: table[path.split("/repos/")[-1].replace("repos/{owner}/{repo}/", "")]

    def test_only_owner_comments_are_shown(self):
        self.fake({"issues/1": item(ME, "本文"),
                   "issues/1/comments": [item(OTHER, "外の人の文章"), item(ME, "決定です"), item(None, "消えた人の文章")]})
        code, text = mod.render(1)
        self.assertEqual(0, code)
        self.assertIn("本文", text)
        self.assertIn("決定です", text)
        self.assertNotIn("外の人の文章", text)
        self.assertNotIn("消えた人の文章", text)
        self.assertIn("2 件", text)

    def test_issue_written_by_others_shows_nothing(self):
        self.fake({"issues/2": item(OTHER, "外の人の本文"), "issues/2/comments": []})
        code, text = mod.render(2)
        self.assertEqual(3, code)
        self.assertNotIn("外の人の本文", text)
        self.assertNotIn("題名", text)

    def test_pr_reviews_and_diff_comments_are_filtered_too(self):
        self.fake({"issues/3": item(ME, "本文", pull_request={}), "issues/3/comments": [],
                   "pulls/3/reviews": [item(OTHER, "外のレビュー"), item(ME, "自分のレビュー")],
                   "pulls/3/comments": [item(OTHER, "外の指摘", path="a.cs", line=1), item(ME, "自分の指摘", path="b.cs", line=2)]})
        _, text = mod.render(3)
        self.assertIn("自分のレビュー", text)
        self.assertIn("自分の指摘", text)
        self.assertNotIn("外のレビュー", text)
        self.assertNotIn("外の指摘", text)

    def test_name_that_only_looks_like_the_owner_is_not_the_owner(self):
        for login in (mod.OWNER.upper(), mod.OWNER + "-", "x" + mod.OWNER, ""):
            self.assertFalse(mod.is_owner({"user": {"login": login}}), login)


if __name__ == "__main__":
    unittest.main()
