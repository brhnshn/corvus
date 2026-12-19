"""Exercise the actual tag recovery logic with a file-backed registry stub."""
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

SCRIPT = Path(__file__).resolve().parents[2] / ".github/deploy-and-promote.sh"
REPO = "ghcr.io/brhnshn/corvus"
OLD, NEW, OTHER = ["sha256:" + c * 64 for c in "abc"]


class RecoveryTests(unittest.TestCase):
    def run_case(self, mode, expected_hub, expected_agent):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            (root / ".github").mkdir()
            for name, body in {
                "git": 'echo main',
                "docker": """
if [[ "$3" == create ]]; then
    tag=$6
    image=$7
else
    tag=$4
fi
case "$tag" in
    *-agent:latest) file=agent ;;
    *:latest) file=hub ;;
    *) exit 2 ;;
esac
if [[ "$3" == inspect ]]; then
    echo "Digest: $(cat "$file")"
elif [[ "$3" == create ]]; then
    echo "${image#*@}" > "$file"
    if [[ "$file" == hub && "${image#*@}" == "$NEW" ]]; then
        case "$MODE" in
            pre_failure) exit 1 ;;
            pre_concurrent) echo "$OTHER" > hub; exit 1 ;;
        esac
    fi
    if [[ "$file" == agent && "$MODE" == partial && "${image#*@}" == "$NEW" ]]; then exit 1; fi
else
    exit 2
fi
""",
                ".github/verify-deploy.sh": """
echo request >> calls
[[ "$(cat hub)" == "$NEW" && "$(cat agent)" == "$OLD" ]] || exit 2
case "$MODE" in
    rejected) exit 1 ;;
    timeout) exit 28 ;;
    concurrent) echo "$OTHER" > hub; exit 1 ;;
esac
"""
            }.items():
                tool = root / name
                tool.write_text("#!/bin/bash\n" + body + "\n")
                tool.chmod(0o700)
            for file in ("hub", "agent"):
                (root / file).write_text(OLD)
            result = subprocess.run(["bash", str(SCRIPT)], cwd=root, timeout=10,
                env=dict(os.environ, MODE=mode, OLD=OLD, NEW=NEW, OTHER=OTHER,
                         PATH=f"{root}:{os.environ['PATH']}", GITHUB_SHA="main", GITHUB_STEP_SUMMARY="summary",
                         HUB_IMAGE=REPO + "@" + NEW, AGENT_IMAGE=REPO + "-agent@" + NEW),
                text=True, capture_output=True)
            self.assertEqual(mode == "success", result.returncode == 0, result.stderr)
            summary = (root / "summary").read_text()
            self.assertIn(REPO + "@" + OLD, summary)
            self.assertIn(REPO + "-agent@" + OLD, summary)
            if mode.startswith("pre_"):
                self.assertFalse((root / "calls").exists())
            else:
                self.assertEqual((root / "calls").read_text(), "request\n")
                if mode != "success":
                    self.assertIn("No automatic database downgrade", summary)
                    self.assertIn("SQLite schema", summary)
            self.assertEqual((root / "hub").read_text().strip(), expected_hub)
            self.assertEqual((root / "agent").read_text().strip(), expected_agent)

    def test_success(self):
        self.run_case("success", NEW, NEW)

    def test_partial_hub_write_before_request(self):
        self.run_case("pre_failure", OLD, OLD)

    def test_concurrent_change_before_request(self):
        self.run_case("pre_concurrent", OTHER, OLD)

    def test_rejection(self):
        self.run_case("rejected", NEW, OLD)

    def test_timeout(self):
        self.run_case("timeout", NEW, OLD)

    def test_concurrent_change(self):
        self.run_case("concurrent", OTHER, OLD)

    def test_partial_agent_write(self):
        self.run_case("partial", NEW, OLD)
