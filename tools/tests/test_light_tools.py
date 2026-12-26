"""tools/ の軽いバグ（issue #3003）: 実在校名の通称・背景描画の引数・動画の速さ・カード絵・needs-heavy・夜間の割当と掃除。"""
import importlib.util
import os
import re
import shutil
import subprocess
import tempfile
import time
import unittest

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
TOOLS = os.path.join(ROOT, "tools")
LIB = os.path.join(TOOLS, "overnight-lib.sh")


def load(name, file):
    spec = importlib.util.spec_from_file_location(name, os.path.join(TOOLS, file))
    m = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(m)
    return m


def git(cwd, *args):
    return subprocess.run(("git",) + args, cwd=cwd, check=True, capture_output=True, text=True).stdout.strip()


def bash(code, *args, timeout=60):
    return subprocess.run(["bash", "-c", code, "_", *args], capture_output=True, text=True, errors="replace", timeout=timeout)


class SchoolNameTests(unittest.TestCase):
    def test_local_government_owner_is_stripped(self):
        c = load("crsn", "check-real-school-names.py").candidates
        self.assertIn("堀川", c("京都市立堀川高等学校"))
        self.assertIn("長崎商業", c("長崎市立長崎商業高等学校"))
        self.assertIn("四日市商業", c("四日市市立四日市商業高等学校"))
        self.assertIn("南", c("横浜市立南高等学校"))

    def test_prefecture_results_unchanged(self):
        c = load("crsn2", "check-real-school-names.py").candidates
        self.assertEqual(c("千葉県立千葉高等学校"), {"千葉県立千葉", "千葉"})
        self.assertIn("船橋", c("市立船橋高校"))
        self.assertIn("日比谷", c("東京都立日比谷高等学校"))


class BackdropArgsTests(unittest.TestCase):
    def parse(self, args):
        src = open(os.path.join(TOOLS, "duel-backdrop-render.py"), encoding="utf-8").read()
        m = re.search(r"^POS = .*?^SAMPLES = .*?$", src, re.S | re.M)
        self.assertTrue(m)
        ns = {"ARGS": args}
        exec(m.group(0), ns)
        return ns["OUT"], ns["WIDTH"], ns["SAMPLES"]

    def test_four_combinations(self):
        self.assertEqual(self.parse(["/o.png"]), ("/o.png", 1920, 96))
        self.assertEqual(self.parse(["/o.png", "--only-wall"]), ("/o.png", 1920, 96))
        self.assertEqual(self.parse(["/o.png", "1024", "48"]), ("/o.png", 1024, 48))
        self.assertEqual(self.parse(["/o.png", "1024", "--no-net", "--fill=0.6"]), ("/o.png", 1024, 96))


class CardArtTests(unittest.TestCase):
    def test_no_black_right_edge(self):
        from PIL import Image
        d = os.path.join(ROOT, "Assets", "UI", "Images", "cards")
        for n in ("buntshift", "infield-in", "outfield-in", "outfield-deep"):
            im = Image.open(os.path.join(d, f"card-{n}.png")).convert("RGB")
            for x in (im.width - 1, im.width - 2):
                col = [im.getpixel((x, y)) for y in range(im.height)]
                self.assertFalse(all(p == (0, 0, 0) for p in col), f"{n} x={x}")


class CatalogPageTests(unittest.TestCase):
    def test_frame_position_follows_current_tile_width(self):
        src = open(os.path.join(TOOLS, "build-motion-catalog-page.py"), encoding="utf-8").read()
        self.assertNotIn("-f * TILE)", src)
        self.assertIn("(-f * tile)", src)
        self.assertIn("tile = parseInt(b.dataset.tile, 10);", src)


class NeedsHeavyTests(unittest.TestCase):
    def test_large_test_file_with_heavy_mark(self):
        tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, tmp)
        os.makedirs(os.path.join(tmp, "tools"))
        shutil.copy(os.path.join(TOOLS, "needs-heavy.sh"), os.path.join(tmp, "tools"))
        git(tmp, "init", "-q", "-b", "main")
        git(tmp, "config", "user.email", "t@example.com")
        git(tmp, "config", "user.name", "t")
        t = os.path.join(tmp, "engine", "KokoSim.Engine.Tests")
        os.makedirs(t)
        open(os.path.join(tmp, "README"), "w").write("x\n")
        git(tmp, "add", "-A"); git(tmp, "commit", "-q", "-m", "base")
        git(tmp, "branch", "base")
        heavy = '[Trait("Category", "Heavy")]\n' + "// pad\n" * 20000        # 先頭に印・約 140KB
        plain = "// pad\n" * 20000
        for name, text in (("BigHeavy.cs", heavy), ("BigPlain.cs", plain)):
            open(os.path.join(t, name), "w").write(text)
            git(tmp, "add", "-A"); git(tmp, "commit", "-q", "-m", name)
            r = subprocess.run(["bash", os.path.join(tmp, "tools", "needs-heavy.sh"), "base", tmp, "HEAD"],
                               capture_output=True, text=True)
            if name == "BigHeavy.cs":
                self.assertIn("Heavy 要", r.stdout)
                git(tmp, "branch", "-f", "base", "HEAD")
            else:
                self.assertNotIn("Heavy 要", r.stdout, r.stdout)


class MotionEncodeTests(unittest.TestCase):
    def test_duration_follows_picked_step(self):
        src = open(os.path.join(TOOLS, "motion-reel-encode.py"), encoding="utf-8").read()
        self.assertIn("duration_ms = round(1000 * step / FPS_SRC)", src)
        for fps_out in (10, 12, 20):
            step = max(1, 24 // fps_out)
            self.assertLess(abs(round(1000 * step / 24) * 24 / step / 1000 - 1), 0.01)


class AssignTests(unittest.TestCase):
    ISSUES = "1\tsb-engine\t0\n2\tsb-unity\t1\n3\tbug-engine\t0\n4\tpost-unity\t1\n5\tpost-engine\t0"

    def assign(self, n):
        r = bash('. "$1"; assign_issues "$2" "$3"', LIB, self.ISSUES, str(n))
        return [tuple(l.split("\t")[:2]) for l in r.stdout.splitlines()]

    def test_single_worker_keeps_order(self):
        self.assertEqual(self.assign(1), [("0", str(i)) for i in range(1, 6)])

    def test_unity_goes_to_worker0_with_more_workers(self):
        a = dict((i, w) for w, i in self.assign(3))
        self.assertEqual((a["2"], a["4"]), ("0", "0"))
        self.assertEqual((a["1"], a["3"], a["5"]), ("1", "2", "1"))


class SetAsideTests(unittest.TestCase):
    def test_branch_advanced_only_on_remote_is_set_aside(self):
        tmp = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, tmp)
        origin, repo, other = (os.path.join(tmp, x) for x in ("origin.git", "repo", "other"))
        subprocess.run(["git", "init", "-q", "--bare", "-b", "main", origin], check=True)
        for d in (repo, other):
            subprocess.run(["git", "clone", "-q", origin, d], check=True, capture_output=True)
            git(d, "config", "user.email", "t@example.com"); git(d, "config", "user.name", "t")
        open(os.path.join(repo, "a"), "w").write("a\n")
        git(repo, "add", "-A"); git(repo, "commit", "-q", "-m", "a"); git(repo, "push", "-q", "origin", "HEAD:main")
        git(other, "pull", "-q", "origin", "main")
        git(other, "checkout", "-q", "-b", "issue/7-agent")
        open(os.path.join(other, "b"), "w").write("b\n")
        git(other, "add", "-A"); git(other, "commit", "-q", "-m", "web edit"); git(other, "push", "-q", "origin", "issue/7-agent")
        sha = git(other, "rev-parse", "HEAD")
        r = bash('. "$1"; REPO_DIR="$2"; owner_pr() { :; }; set_aside_previous_branch 7 issue/7-agent', LIB, repo)
        self.assertTrue(r.stdout.startswith("issue/7-agent-prev|"), r.stdout + r.stderr)
        self.assertEqual(git(origin, "rev-parse", "issue/7-agent-prev"), sha)

    def test_failure_leaves_a_reason(self):
        tmp = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, tmp)
        origin, repo = os.path.join(tmp, "origin.git"), os.path.join(tmp, "repo")
        subprocess.run(["git", "init", "-q", "--bare", "-b", "main", origin], check=True)
        subprocess.run(["git", "clone", "-q", origin, repo], check=True, capture_output=True)
        git(repo, "config", "user.email", "t@example.com"); git(repo, "config", "user.name", "t")
        open(os.path.join(repo, "a"), "w").write("a\n")
        git(repo, "add", "-A"); git(repo, "commit", "-q", "-m", "a"); git(repo, "push", "-q", "origin", "HEAD:refs/heads/issue/7-agent")
        git(repo, "remote", "set-url", "--push", "origin", os.path.join(tmp, "nowhere.git"))
        r = bash('. "$1"; REPO_DIR="$2"; owner_pr() { :; }; set_aside_previous_branch 7 issue/7-agent', LIB, repo)
        self.assertEqual(r.stdout.strip(), "FAILED")
        self.assertIn("退避できない", r.stderr)


class StopSessionTests(unittest.TestCase):
    def alive(self, pid):
        r = subprocess.run(["ps", "-p", str(pid), "-o", "stat="], capture_output=True, text=True)
        return r.returncode == 0 and not r.stdout.strip().startswith("Z")

    def test_nothing_survives_normal_exit_and_timeout(self):
        tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, tmp)
        fake = os.path.join(tmp, "claude")
        open(fake, "w").write('#!/bin/bash\n(sleep 300 & echo $! >> "$OUT"; wait) &\nsleep 300 &\necho $! >> "$OUT"\n[ -f "$QUICK" ] && exit 0\nwait\n')
        os.chmod(fake, 0o755)
        for quick in (True, False):
            out = os.path.join(tmp, f"pids-{quick}")
            q = os.path.join(tmp, "QUICK")
            if quick:
                open(q, "w").close()
            elif os.path.exists(q):
                os.remove(q)
            code = r'''. "$1"
( in_own_group "$2" ) < /dev/null > /dev/null 2>&1 &
pid=$!
( sleep 1.7; stop_session "$pid" ) & wd=$!
wait "$pid"
stop_helper "$wd"
stop_group "$pid"
'''
            env = dict(os.environ, OUT=out, QUICK=q)
            subprocess.run(["bash", "-c", code, "_", LIB, fake], env=env, timeout=60)
            time.sleep(0.5)
            pids = [int(x) for x in open(out).read().split()]
            self.assertTrue(pids)
            for p in pids:
                self.assertFalse(self.alive(p), f"quick={quick} pid {p} が残った")
            left = subprocess.run(["pgrep", "-f", "sleep 1\\.7$"], capture_output=True, text=True).stdout.split()
            self.assertEqual(left, [])

    def test_run_session_reports_timeout(self):
        tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, tmp)
        fake = os.path.join(tmp, "claude")
        open(fake, "w").write("#!/bin/bash\nsleep 300 &\nwait\n")
        os.chmod(fake, 0o755)
        agent = os.path.join(TOOLS, "overnight-agent.sh")
        code = r'''. "$1"
eval "$(awk '/^run_session\(\) \{/,/^\}/' "$2")"
CLAUDE_BIN="$3"; ISSUE_TIMEOUT=1; STALL_TIMEOUT=99999; LOG_DIR="$4"; HOME="$4"
run_session 7 "$4" prompt m fb "$4/log"
echo "T=$SESSION_TIMED_OUT S=$SESSION_STALLED"
'''
        r = subprocess.run(["bash", "-c", code, "_", LIB, agent, fake, tmp], capture_output=True, text=True, timeout=60)
        self.assertIn("T=1 S=0", r.stdout, r.stderr)

    def test_no_backslash_backtick_pair_in_shell_tools(self):
        for f in os.listdir(TOOLS):
            if f.endswith(".sh"):
                self.assertNotIn("\\\\`", open(os.path.join(TOOLS, f), encoding="utf-8").read(), f)


if __name__ == "__main__":
    unittest.main()
