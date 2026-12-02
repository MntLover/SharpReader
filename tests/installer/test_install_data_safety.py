"""Static guard for the upgrade package's treatment of installation data."""
from pathlib import Path
import re
import unittest


class UpgradeDataSafetyTests(unittest.TestCase):
    def test_release_payload_excludes_user_data_and_does_not_delete_it_during_install(self):
        repo = Path(__file__).resolve().parents[2]
        source = (repo / "installer/Libzora.iss").read_text(encoding="utf-8-sig")
        sections = {
            name.lower(): body
            for name, body in re.findall(r"(?ms)^\[([^\]]+)\]\s*\n(.*?)(?=^\[|\Z)", source)
        }
        files = sections["files"]
        exclusions = re.search(r'Excludes:\s*"([^"]+)"', files, re.IGNORECASE)
        self.assertIsNotNone(exclusions)
        excluded = {value.lower() for value in exclusions.group(1).split(";")}
        for path in ("data", "backups", "browser-data", "regions", "plugins", "plugin-data"):
            self.assertIn(path + r"\*", excluded)
        self.assertIn("app-root.json", excluded)
        self.assertNotIn("installdelete", sections)
        self.assertIn("uninstalldelete", sections)


if __name__ == "__main__":
    unittest.main()
