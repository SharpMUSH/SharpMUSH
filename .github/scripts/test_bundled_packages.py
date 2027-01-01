import unittest

from bundled_packages import ENTRY, LIST, ROOT, order, read_install, read_packages, render


def manifest(*depends, bridge=False, handler=None):
    lines = ["package: demo", "version: 1.0.0"]
    if bridge:
        lines.append("bridge: true")
    if depends:
        lines.append("depends:")
        for needed in depends:
            lines += [f"  - package: {needed}", '    version: ">=1.0"']
    if handler:
        lines += ["objects:", "  - ref: handler", f'    target: "{{{{${handler}_handler}}}}"']
    return "\n".join(lines) + "\n"


class BundledPackagesTests(unittest.TestCase):
    def entry(self, package, packages, known=()):
        text = render(packages, known)
        return next(line.strip() for line in text.splitlines() if line.startswith(f'\t\tnew("{package}"'))

    def test_a_package_without_a_bundle_file_is_installed_by_hand(self):
        self.assertEqual(self.entry("finger", {"finger": (manifest(), None)}),
                         'new("finger", BundledPackageHandler.None, InstallAtFirstBoot: false),')

    def test_each_install_value(self):
        for value, arguments in (("first-boot", "InstallAtFirstBoot: true"),
                                 ("setup", "InstallAtFirstBoot: false, SuggestAtSetup: true"),
                                 ("by-hand", "InstallAtFirstBoot: false")):
            packages = {"demo": (manifest(bridge=True), f"# Why.\ninstall: {value}\n")}
            self.assertEqual(self.entry("demo", packages), f'new("demo", BundledPackageHandler.None, {arguments}),')

    def test_a_bridge_is_in_a_new_game_only_when_all_it_joins_are(self):
        packages = {"help": (manifest(), "install: first-boot\n"), "scene": (manifest(), "install: first-boot\n"),
                    "jobs": (manifest(), None), "scene-help": (manifest("help", "scene", bridge=True), None),
                    "jobs-help": (manifest("help", "jobs", bridge=True), None)}
        self.assertIn("InstallAtFirstBoot: true, Bridge: true", self.entry("scene-help", packages))
        self.assertIn("InstallAtFirstBoot: false, Bridge: true", self.entry("jobs-help", packages))

    def test_the_handler_comes_from_the_manifest(self):
        packages = {"web": (manifest(handler="http"), None), "events": (manifest(handler="event"), None)}
        self.assertIn("BundledPackageHandler.Http", self.entry("web", packages))
        self.assertIn("BundledPackageHandler.Event", self.entry("events", packages))

    def test_a_listed_package_keeps_its_place_and_a_new_one_follows_what_it_needs(self):
        depends = {"b": [], "a": [], "c": ["b"], "z": []}
        self.assertEqual(order(["b", "a", "gone"], depends), ["b", "c", "a", "z"])

    def test_a_package_moves_behind_a_dependency_it_gained(self):
        self.assertEqual(order(["a", "b", "c"], {"a": ["b"], "b": [], "c": []}), ["b", "a", "c"])

    def test_a_loop_is_refused(self):
        for known in ([], ["a", "b"]):
            with self.assertRaisesRegex(ValueError, "loop"):
                order(known, {"a": ["b"], "b": ["a"]})

    def test_a_dependency_that_is_not_bundled_is_refused(self):
        with self.assertRaisesRegex(ValueError, "not bundled"):
            render({"a": (manifest("elsewhere"), None)}, [])

    def test_a_bundle_file_holds_one_known_value(self):
        for text in ("", "install: sometimes\n", "install: setup\nbridge: true\n"):
            with self.assertRaises(ValueError):
                read_install("demo", text)

    def test_the_list_in_the_repository_is_current(self):
        current = (ROOT / LIST).read_text(encoding="utf-8")
        self.assertEqual(render(read_packages(ROOT), ENTRY.findall(current)), current)


if __name__ == "__main__":
    unittest.main()
