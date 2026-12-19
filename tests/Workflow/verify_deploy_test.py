"""Offline verification of the deployment gate. No Docker daemon or external HTTP."""
import os
import subprocess
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


class DeploymentGateTests(unittest.TestCase):
    def run_case(self, post, body, ready, build, ok):
        with tempfile.TemporaryDirectory() as directory:
            tmp = Path(directory)
            for name, program in {
                "sleep": "exit 0",
                "curl": """
auth=""
while [[ $# -gt 1 ]]; do
    if [[ "$1" == "Authorization: Bearer "* ]]; then auth=$1; fi
    if [[ "$1" == "-o" ]]; then file=$2; fi
    shift
done
if [[ "$1" == "deploy" ]]; then
    [[ "$auth" == "Authorization: Bearer test" ]] || exit 1
    echo POST >> "$CALLS"
    printf '%s' "$BODY" > "$file"
    printf '%s' "$POST"
elif [[ "$1" == "ready" ]]; then
    [[ "$auth" == "Authorization: Bearer readonly" ]] || exit 1
    printf '%s' "$BUILD" > "$file"
    printf '%s' "$READY"
else
    exit 1
fi"""
            }.items():
                tool = tmp / name
                tool.write_text("#!/bin/bash\n" + program + "\n")
                tool.chmod(0o700)
            result = subprocess.run(
                ["bash", str(ROOT / ".github/verify-deploy.sh")],
                env=dict(os.environ, PATH=f"{tmp}:{os.environ['PATH']}",
                         POST=post, BODY=body, READY=ready, BUILD=build,
                         DEPLOY_URL="deploy", DEPLOY_TOKEN="test", DEPLOY_PAYLOAD="{}",
                         CORVUS_READY_URL="ready", CORVUS_READY_TOKEN="readonly", EXPECTED_BUILD="new", CALLS=str(tmp / "calls")),
                text=True, capture_output=True, timeout=15)
            self.assertNotIn("readonly", result.stdout + result.stderr)
            self.assertEqual(ok, result.returncode == 0, result.stderr)
            self.assertEqual(["POST"], (tmp / "calls").read_text().splitlines())

    def test_exact_build(self):
        self.run_case("202", "{}", "200", "new", True)

    def test_redirect(self):
        self.run_case("302", "{}", "200", "new", False)

    def test_failed_payload(self):
        self.run_case("200", '{"success":false}', "200", "new", False)

    def test_stale_build(self):
        self.run_case("200", "{}", "200", "old", False)

    def test_unavailable(self):
        self.run_case("202", "{}", "503", "new", False)

    def test_agent_install_contract(self):
        for doc in ("README.md", "README.tr.md"):
            text = (ROOT / doc).read_text()
            self.assertIn("CORVUS_NODE_KEY=", text)
            self.assertIn("CORVUS_HUB_URL=", text)
            self.assertIn("/api/v1/agent/tunnel", text)
            self.assertNotIn("CORVUS_SYSTEM_TOKEN", text)


if __name__ == "__main__":
    unittest.main()
