"""tools/run-editmode-tests.py: Unity を動かさずに、待ち方・まとめ方・終了コードを確かめる（issue #2709）。"""
import importlib.util
import json
import os
import tempfile
import unittest
from unittest import mock

_p = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "run-editmode-tests.py")
_s = importlib.util.spec_from_file_location("run_editmode_tests", _p)
mod = importlib.util.module_from_spec(_s)
_s.loader.exec_module(mod)


def test(name, state="Passed", seconds=0.1, message=""):
    return {"fullName": mod.PREFIX + name, "state": state, "durationSeconds": seconds, "message": message}


def finished(*tests, status=None):
    failed = sum(t["state"] == "Failed" for t in tests)
    return {"success": True, "data": {"status": status or ("failed" if failed else "succeeded"), "result": {
        "summary": {"total": len(tests), "passed": len(tests) - failed, "failed": failed, "skipped": 0,
                    "durationSeconds": sum(t["durationSeconds"] for t in tests)}, "results": list(tests)}}}


class FakeMcp:
    def __init__(self, *replies):
        self.replies, self.calls = list(replies), []

    def init(self):
        pass

    def tool(self, name, args, timeout=30):
        self.calls.append((name, args))
        if name == "run_tests":
            return {"result": {"success": True, "data": {"job_id": "j1"}}}   # 本物と同じく包んで返す
        r = self.replies.pop(0)
        if isinstance(r, Exception):
            raise r
        return r


class RunTests(unittest.TestCase):
    def run_main(self, args, *replies, state="待機中"):
        self.mcp = FakeMcp(*replies)
        with tempfile.TemporaryDirectory() as out, mock.patch.object(mod, "POLL_SECONDS", 0), \
                mock.patch.object(mod.verify, "probe", return_value=(state, "verify@1" if state != "未接続" else None)):
            rc = mod.main(args + ["--out", out], mcp=self.mcp)
            try:
                with open(os.path.join(out, "result.json")) as f:
                    self.result = json.load(f)
                with open(os.path.join(out, "result.md")) as f:
                    self.md = f.read()
            except FileNotFoundError:
                self.result = self.md = None
        return rc

    def test_all_passed(self):
        self.assertEqual(self.run_main(["--all"], finished(test("A.X"), test("B.Y", seconds=9))), 0)
        self.assertNotIn("group_names", self.mcp.calls[0][1])
        self.assertEqual(self.result["slow_classes"], [{"class": "B", "seconds": 9.0}])

    def test_failure_is_reported_with_its_message(self):
        self.assertEqual(self.run_main(["A"], finished(test("A.X", "Failed", message="期待と違う"), test("A.Z(1.5)"))), 1)
        self.assertEqual(self.mcp.calls[0][1]["group_names"], ["KokoSim.EditorTests.A"])
        self.assertEqual(self.result["failures"][0]["name"], "A.X")
        self.assertIn("期待と違う", self.md)

    def test_local_paths_do_not_leak(self):
        path = os.path.join(os.path.expanduser("~"), "x", "A.cs")
        self.run_main(["A"], finished(test("A.X", "Failed", message="at " + path)))
        self.assertNotIn(os.path.expanduser("~"), self.md)

    def test_local_paths_do_not_leak_when_the_message_is_cut(self):
        # 600文字の切れ目がホームのパスの途中（最後の1文字の手前）に来る長い失敗文
        home = os.path.expanduser("~")
        head = "x" * (600 - (len(home) - 1))
        self.run_main(["A"], finished(test("A.X", "Failed", message=head + home + "/A.cs")))
        self.assertIn(head + "~", self.md)
        self.assertNotIn(home[:-1], self.md)

    def test_silence_during_a_heavy_test_is_waited_out(self):
        running = {"success": True, "data": {"status": "running", "progress": {"completed": 1, "total": 2}}}
        lost = {"success": False, "error": "TimeoutError", "data": None}
        self.assertEqual(self.run_main(["--all"], running, OSError("切れた"), lost, finished(test("A.X"))), 0)

    def test_a_forgotten_job_ends_at_once_with_the_reason(self):
        gone = {"success": False, "error": "Unknown job_id.", "data": None}
        with mock.patch("sys.stderr") as err:
            rc = self.run_main(["--all"], gone)
        self.assertEqual(rc, 2)
        self.assertEqual(len(self.mcp.calls), 2, "run_tests と get_test_job 1回だけ（待ち続けない）")
        self.assertIn("再起動", "".join(c.args[0] for c in err.write.call_args_list))

    def test_failed_without_results_shows_the_error(self):
        broken = {"success": True, "data": {"status": "failed", "error": "コンパイルで中断"}}
        with mock.patch("sys.stderr") as err:
            rc = self.run_main(["--all"], broken)
        self.assertEqual(rc, 2)
        self.assertIn("コンパイルで中断", "".join(c.args[0] for c in err.write.call_args_list))

    def test_nothing_ran_is_not_a_success(self):
        self.assertEqual(self.run_main(["NoSuchTests"], finished()), 2)

    def test_editor_not_ready(self):
        self.assertEqual(self.run_main(["--all"], state="Play 中"), 2)
        self.assertEqual(self.run_main(["--all"], state="未接続"), 2)
        self.assertEqual(self.mcp.calls, [])

    def test_timeout(self):
        self.assertEqual(self.run_main(["--all", "--timeout", "0"]), 2)

    def test_needs_classes_or_all(self):
        self.assertEqual(self.run_main([]), 2)
        self.assertEqual(self.run_main(["--all", "A"]), 2)
        self.assertEqual(self.mcp.calls, [])

    def asked(self, *args):
        """引数ごとに、Unity へ渡した絞り込み（重さの印・クラス）を返す。"""
        self.assertEqual(self.run_main(list(args), finished(test("A.X"))), 0)
        sent = self.mcp.calls[0][1]
        return sent.get("category_names"), sent.get("group_names")

    def test_named_classes_keep_their_heavy_tests(self):
        # 黙って外すと、重いテストの失敗を名前で確かめ直したときに、走らせないまま「失敗0」になる（issue #3098）
        self.assertEqual(self.asked("WebDemoBuildTests"), (None, [mod.PREFIX + "WebDemoBuildTests"]))

    def test_all_includes_heavy_tests(self):
        self.assertEqual(self.asked("--all"), (None, None))

    def test_light_and_heavy_split_the_whole_set(self):
        self.assertEqual(self.asked("--light"), (["!Heavy"], None))
        self.assertEqual(self.asked("--heavy"), (["Heavy"], None))

    def test_light_and_heavy_can_narrow_named_classes(self):
        named = [mod.PREFIX + "WebDemoBuildTests"]
        self.assertEqual(self.asked("--light", "WebDemoBuildTests"), (["!Heavy"], named))
        self.assertEqual(self.asked("--heavy", "WebDemoBuildTests"), (["Heavy"], named))

    def test_conflicting_sets_are_refused(self):
        for args in (["--light", "--heavy"], ["--all", "--light"], ["--all", "--heavy"]):
            self.assertEqual(self.run_main(args), 2, args)
            self.assertEqual(self.mcp.calls, [])


if __name__ == "__main__":
    unittest.main()
