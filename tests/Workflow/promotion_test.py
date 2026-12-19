"""Offline checks on the ordered promotion steps in both GitHub workflows."""
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[2] / ".github/workflows"
BUILD = "${{ github.sha }}-${{ github.run_id }}-${{ github.run_attempt }}"
IMAGES = {"hub": "ghcr.io/brhnshn/corvus", "agent": "ghcr.io/brhnshn/corvus-agent"}


def steps(workflow, job):
    # Match only the selected publishing job and its named steps. Keep this
    # independent of PyYAML, which is not installed by either workflow.
    text = (ROOT / workflow).read_text(encoding='utf-8')
    body = text.split(f"\n  {job}:\n", 1)[1]
    body = re.split(r"^  [^\s]", body, maxsplit=1, flags=re.M)[0]
    return re.split(r"^      - name: ", body, flags=re.M)[1:]


class PromotionTests(unittest.TestCase):
    def index(self, items, marker):
        indexes = [i for i, step in enumerate(items) if marker in step]
        self.assertEqual(len(indexes), 1, marker)
        return indexes[0]

    def check_gates(self, items):
        symbols = self.index(items, "--target symbols")
        verify = self.index(items, "run: bash .github/verify-artifacts.sh")
        upload = self.index(items, "uses: actions/upload-artifact@")
        promote = self.index(items, "run: bash .github/deploy-and-promote.sh")
        self.assertTrue(symbols < verify < upload < promote)
        for i in (symbols, verify, upload, promote):
            self.assertNotRegex(items[i], r"(?m)^ +(?:continue-on-error|if):")
        self.assertIn("EXPECTED: " + BUILD, items[verify])
        self.assertIn("if-no-files-found: error", items[upload])
        self.assertIn("path: debug/**/*.dbg", items[upload])
        self.assertIn("EXPECTED_BUILD: " + BUILD, items[promote])
        self.assertIn("DEPLOY_PAYLOAD: ${{ secrets.DEPLOY_PAYLOAD }}", items[promote])
        self.assertNotIn(":latest", "".join(items))
        for key, repo in IMAGES.items():
            build = self.index(items, f"id: {key}\n")
            self.assertLess(build, symbols)
            self.assertIn("APP_BUILD=" + BUILD, items[build])
            binding = key.upper() + "_IMAGE: " + repo + "@${{ steps." + key + ".outputs.digest }}"
            self.assertIn(binding, items[verify])
            self.assertIn(binding, items[promote])
        return upload, promote

    def test_release_notes(self):
        for name in ("CHANGELOG.md", "CHANGELOG.tr.md"):
            text = (ROOT.parents[1] / name).read_text(encoding="utf-8")
            notes = re.search(r"^## \[2\.0\.0\][^\n]*\n(.*?)(?=^## |\Z)", text, re.M | re.S)
            self.assertIsNotNone(notes, name)
            self.assertIn("SQLite", notes[1])

    def test_ci_requires_verified_artifacts_before_latest_and_deployment(self):
        self.check_gates(steps("ci.yml", "release-and-deploy"))

    def test_release_tags_only_the_verified_digests_after_upload(self):
        items = steps("release.yml", "publish-release")
        upload, promote = self.check_gates(items)
        version = self.index(items, "VERSION: ${{ steps.resolve_version.outputs.version }}")
        self.assertTrue(upload < promote < version)
        self.assertNotRegex(items[version], r"(?m)^ +(?:continue-on-error|if):")
        self.assertNotIn("imagetools create", "".join(items[:version]))
        for key, repo in IMAGES.items():
            build = items[self.index(items, f"id: {key}\n")]
            self.assertNotRegex(build, r"(?m)^ +(?:push|tags):")
            self.assertIn(f"outputs: type=image,name={repo},push-by-digest=true,name-canonical=true,push=true\n", build)
            self.assertIn(key.upper() + "_IMAGE: " + repo + "@${{ steps." + key + ".outputs.digest }}", items[version])
            self.assertIn(f'imagetools create --prefer-index=false -t "{repo}:$VERSION" "${key.upper()}_IMAGE"', items[version])
        release = self.index(items, "uses: softprops/action-gh-release@")
        self.assertGreater(release, version)
        self.assertNotRegex(items[release], r"(?m)^ +if:")
        self.assertIn("tag_name: ${{ steps.resolve_version.outputs.tag }}", items[release])


if __name__ == "__main__":
    unittest.main()
