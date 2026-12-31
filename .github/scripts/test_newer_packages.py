import contextlib
import io
import json
import subprocess
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest import mock

import newer_packages
from newer_packages import accepts, check, main, read_list, unfit


def manifest(version, needs=()):
    depends = "".join(f'  - package: {package}\n    version: "{constraint}"\n' for package, constraint in needs)
    return f"package: demo\nversion: {version}\n" + (f"depends:\n{depends}" if needs else "")


class NewerPackagesTests(unittest.TestCase):
    def test_the_list_in_this_checkout_is_in_order(self):
        with contextlib.redirect_stdout(io.StringIO()):
            self.assertEqual(main(["check"]), 0)

    def test_the_list_is_read(self):
        self.assertEqual(read_list("# note\nserver: 1.4.1\npackages:\n  bboards: 1.21.2 # fix\n  jobs: \"1.2.0\"\n"),
                         ("1.4.1", {"bboards": "1.21.2", "jobs": "1.2.0"}))
        self.assertEqual(read_list("server: 1.4.1\npackages:\n"), ("1.4.1", {}))
        for wrong in ("packages:\n", "server: 1.4.1\npackages:\n  bboards\n",
                      "server: 1.4.1\npackages:\n  a: 1.0.0\n  a: 1.0.1\n"):
            with self.assertRaises(ValueError):
                read_list(wrong)

    def test_a_list_for_another_release_has_to_be_emptied(self):
        self.assertIn("empty the list", check("1.4.1", {}, "1.5.0", {}.get)[0])

    def test_a_listed_version_has_to_exist(self):
        now = {"demo": manifest("1.2.0")}
        self.assertEqual(check("1.4.1", {"demo": "1.2.0"}, "1.4.1", now.get), [])
        self.assertEqual(check("1.4.1", {"demo": "1.1.0"}, "1.4.1", now.get), [])
        self.assertIn("is at 1.2.0", check("1.4.1", {"demo": "1.3.0"}, "1.4.1", now.get)[0])
        self.assertIn("there is no", check("1.4.1", {"other": "1.0.0"}, "1.4.1", now.get)[0])

    def test_constraints(self):
        self.assertTrue(accepts(">=1.31", "1.31.0"))
        self.assertFalse(accepts(">=1.31", "1.30.9"))
        self.assertTrue(accepts(">=1.0 <2", "1.9.0"))
        self.assertFalse(accepts(">=1.0 <2", "2.0.0"))

    def test_a_listed_version_has_to_fit_the_release(self):
        released = {"demo": manifest("1.0.0"), "base": manifest("2.0.0")}.get
        fits = lambda packages, text: unfit(packages, {p: text for p in packages}, released)
        self.assertEqual(fits({"demo": "1.0.1"}, manifest("1.0.1", [("base", ">=2.0")])), [])
        self.assertIn("already has", fits({"demo": "1.0.0"}, manifest("1.0.0"))[0])
        self.assertIn("does not come with", fits({"new": "1.0.0"}, manifest("1.0.0"))[0])
        self.assertIn("List a newer base", fits({"demo": "1.0.1"}, manifest("1.0.1", [("base", ">=2.1")]))[0])

    def test_pack_takes_the_listed_version_from_history(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / "repo"
            package = root / "examples/packages/demo"
            package.mkdir(parents=True)
            (root / "Directory.Build.props").write_text(
                "<Project><PropertyGroup><SharpMUSHVersion>1.4.1</SharpMUSHVersion></PropertyGroup></Project>")

            def git(*arguments):
                subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.test", "-c", "commit.gpgsign=false",
                                *arguments], cwd=root, check=True, capture_output=True)

            git("init", "-q")
            for version, note in (("1.0.0", "old"), ("1.0.1", "fixed"), ("1.1.0", "needs a newer server")):
                (package / "package.yaml").write_text(manifest(version))
                (package / "wiki").mkdir(exist_ok=True)
                (package / "wiki/note.md").write_text(note)
                (root / newer_packages.LIST).write_text("server: 1.4.1\npackages:\n  demo: 1.0.1\n")
                git("add", ".")
                git("commit", "-qm", version)
                if version == "1.0.0":
                    git("tag", "v1.4.1")

            out = Path(directory) / "out"
            with mock.patch.object(newer_packages, "ROOT", root), contextlib.redirect_stdout(io.StringIO()):
                self.assertEqual(main(["pack", str(out)]), 0)
            with zipfile.ZipFile(out / "bundled-packages.zip") as archive:
                self.assertEqual(archive.read("demo/wiki/note.md"), b"fixed")
                self.assertEqual(json.loads(archive.read("catalogue.json"))["server"], "1.4.1")
            self.assertEqual((out / "packages/demo/wiki/note.md").read_text(), "fixed")


if __name__ == "__main__":
    unittest.main()
