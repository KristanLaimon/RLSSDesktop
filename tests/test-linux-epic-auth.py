import os
import subprocess
import tempfile
import time
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
HELPER = ROOT / "scripts/linux-epic-auth.py"
SCHEME = "eos.0123456789abcdef0123456789abcdef"


class EpicReturnTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.root = Path(self.tmp.name)
        for directory in ("config", "data/applications", "runtime"):
            (self.root / directory).mkdir(parents=True)
        self.env = dict(os.environ, HOME=str(self.root), XDG_CONFIG_HOME=str(self.root / "config"),
                        XDG_DATA_HOME=str(self.root / "data"), XDG_RUNTIME_DIR=str(self.root / "runtime"),
                        XDG_CURRENT_DESKTOP="XFCE")
        (self.root / "config/mimeapps.list").write_text("[Default Applications]\ntext/plain=keep.desktop;\n")

    def tearDown(self):
        self.tmp.cleanup()

    def start(self):
        return subprocess.Popen(["python3", str(HELPER), "server", SCHEME], env=self.env,
                                stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)

    def test_callback_and_cleanup(self):
        process = self.start()
        try:
            self.assertEqual(process.stdout.readline(), "READY\n")
            sockets = list((self.root / "runtime").glob("rlss-epic-*/return.sock"))
            self.assertEqual(len(sockets), 1)
            uri = SCHEME + "://return?code=test"
            subprocess.run(["python3", str(HELPER), "callback", str(sockets[0]), uri],
                           env=self.env, check=True, timeout=5)
            self.assertEqual(process.stdout.readline().strip(), uri)
            self.assertEqual(process.wait(timeout=10), 0)
            contents = (self.root / "config/mimeapps.list").read_text()
            self.assertIn("text/plain=keep.desktop;", contents)
            self.assertNotIn(SCHEME, contents)
            self.assertFalse(list((self.root / "data/applications").glob("rlssdesk-epic-*.desktop")))
        finally:
            if process.poll() is None:
                process.terminate()
                process.wait(timeout=10)
            process.stdout.close()
            process.stderr.close()

    def test_existing_handler_is_preserved(self):
        config = self.root / "config/mimeapps.list"
        original = "[Default Applications]\nx-scheme-handler/" + SCHEME + "=existing.desktop;\n"
        config.write_text(original)
        (self.root / "data/applications/existing.desktop").write_text("[Desktop Entry]\nType=Application\nName=Existing\nExec=true\n")
        process = self.start()
        try:
            stdout, _ = process.communicate(timeout=10)
            self.assertNotEqual(process.returncode, 0)
            self.assertNotIn("READY", stdout)
            self.assertEqual(config.read_text(), original)
        finally:
            if process.poll() is None:
                process.terminate()
                process.communicate(timeout=10)

    def test_native_runtime_receives_callback(self):
        binary = self.root / "native-test"
        subprocess.run(["cc", "-D_DEFAULT_SOURCE", "-std=c11", "-Wall", "-Wextra", "-Werror", "-I", str(ROOT / "src/src"),
                        str(ROOT / "src/test/epic_return_linux_test.c"), str(ROOT / "src/src/luna_epic_linux.c"),
                        "-o", str(binary)], check=True, timeout=30)
        bin_dir = self.root / "bin"
        bin_dir.mkdir()
        opener = bin_dir / "xdg-open"
        opener.write_text('#!/bin/sh\nprintf "%s" "$1" > "$OPENER_OUTPUT"\n')
        opener.chmod(0o755)
        marker = self.root / "opened-url"
        env = dict(self.env, LUNARIA_EPIC_HELPER=str(HELPER), OPENER_OUTPUT=str(marker),
                   PATH=str(bin_dir) + os.pathsep + self.env["PATH"])
        process = subprocess.Popen([str(binary)], env=env, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            self.assertEqual(process.stdout.readline(), "READY\n")
            sockets = list((self.root / "runtime").glob("rlss-epic-*/return.sock"))
            self.assertEqual(len(sockets), 1)
            subprocess.run(["python3", str(HELPER), "callback", str(sockets[0]), SCHEME + "://return?code=test"],
                           env=env, check=True, timeout=5)
            self.assertEqual(process.wait(timeout=10), 0)
            self.assertEqual(marker.read_text(), "https://accounts.epicgames.com/test")
            self.assertNotIn(SCHEME, (self.root / "config/mimeapps.list").read_text())
        finally:
            if process.poll() is None:
                process.terminate()
                process.wait(timeout=10)
            process.stdout.close()
            process.stderr.close()

    def test_rejects_other_protocol_and_cleans_up(self):
        process = self.start()
        try:
            self.assertEqual(process.stdout.readline(), "READY\n")
            sockets = list((self.root / "runtime").glob("rlss-epic-*/return.sock"))
            subprocess.run(["python3", str(HELPER), "callback", str(sockets[0]), "other://return"],
                           env=self.env, check=True, timeout=5)
            stdout, _ = process.communicate(timeout=10)
            self.assertNotEqual(process.returncode, 0)
            self.assertNotIn("other://", stdout)
            self.assertNotIn(SCHEME, (self.root / "config/mimeapps.list").read_text())
        finally:
            if process.poll() is None:
                process.terminate()
                process.communicate(timeout=10)

    def test_termination_cleans_up_registration(self):
        process = self.start()
        try:
            self.assertEqual(process.stdout.readline(), "READY\n")
            process.terminate()
            process.communicate(timeout=30)
            self.assertNotIn(SCHEME, (self.root / "config/mimeapps.list").read_text())
            self.assertFalse(list((self.root / "data/applications").glob("rlssdesk-epic-*.desktop")))
        finally:
            if process.poll() is None:
                process.kill()
                process.communicate(timeout=10)

    def test_symlinked_config_is_left_untouched(self):
        config = self.root / "config/mimeapps.list"
        target = self.root / "config/actual.list"
        original = config.read_text()
        config.rename(target)
        config.symlink_to(target)
        process = self.start()
        try:
            stdout, _ = process.communicate(timeout=10)
            self.assertNotEqual(process.returncode, 0)
            self.assertNotIn("READY", stdout)
            self.assertTrue(config.is_symlink())
            self.assertEqual(target.read_text(), original)
        finally:
            if process.poll() is None:
                process.terminate()
                process.communicate(timeout=10)

    def test_parent_exit_cleans_up_registration(self):
        wrapper = (
            "import subprocess,sys; "
            "p=subprocess.Popen([sys.executable,sys.argv[1],'server',sys.argv[2]],stdout=subprocess.PIPE,text=True); "
            "print(p.stdout.readline().strip(),flush=True)"
        )
        parent = subprocess.Popen(["python3", "-c", wrapper, str(HELPER), SCHEME], env=self.env,
                                  stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        try:
            self.assertEqual(parent.stdout.readline(), "READY\n")
            parent.wait(timeout=10)
            deadline = time.monotonic() + 10
            while time.monotonic() < deadline and list((self.root / "data/applications").glob("rlssdesk-epic-*.desktop")):
                time.sleep(0.1)
            self.assertFalse(list((self.root / "data/applications").glob("rlssdesk-epic-*.desktop")))
            self.assertNotIn(SCHEME, (self.root / "config/mimeapps.list").read_text())
        finally:
            if parent.poll() is None:
                parent.kill()
                parent.wait(timeout=10)
            parent.stdout.close()
            parent.stderr.close()


if __name__ == "__main__":
    unittest.main()
