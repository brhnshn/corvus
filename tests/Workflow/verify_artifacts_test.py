"""Offline release gate checks using a Docker CLI fixture and real GNU ELF tools."""
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]
SCRIPT = ROOT / ".github/verify-artifacts.sh"
HUB = "ghcr.io/brhnshn/corvus@sha256:" + "a" * 64
AGENT = "ghcr.io/brhnshn/corvus-agent@sha256:" + "b" * 64
BUILD = "f" * 40 + "-8765-1"
PAIRS = (("Dockerfile", "Corvus.Api"), ("Dockerfile.agent", "Corvus.Agent"))

# Only the fixture implements docker. Unknown commands fail and are logged.
DOCKER = r"""#!/usr/bin/env python3
import json, os, shutil, sys
from pathlib import Path

args = sys.argv[1:]
with open("calls", "a") as stream:
    print(json.dumps(args), file=stream)
images = json.loads(Path("images.json").read_text())
names = {"1"*64: "Corvus.Api", "2"*64: "Corvus.Agent"}
if args[:1] == ["pull"] and len(args) == 2 and args[1] in images:
    pass
elif args[:2] == ["image", "inspect"] and len(args) == 3:
    print(json.dumps([images[args[2]]]))
elif args[:1] == ["create"] and len(args) == 2:
    cid = list(names)[list(images).index(args[1])]
    Path(cid).touch(exist_ok=False)
    print(cid)
elif args[:1] == ["cp"] and len(args) == 3:
    cid, src = args[1].split(":", 1)
    if not Path(cid).is_file() or src != "/app/" + names[cid]:
        sys.exit(31)
    if os.getenv("FAIL_COPY") == names[cid]:
        sys.exit(32)
    shutil.copy2(names[cid], args[2])
elif args[:1] == ["rm"] and args[-1] in names:
    Path(args[-1]).unlink()
    print(args[-1])
else:
    Path("unexpected").write_text(repr(args))
    sys.exit(33)
"""


class ArtifactGateTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.build = tempfile.TemporaryDirectory()
        cls.addClassCleanup(cls.build.cleanup)
        for index, (_, binary) in enumerate(PAIRS):
            # Distinct source and build IDs. Only the companion file keeps debug info.
            exe = Path(cls.build.name) / binary
            subprocess.run(["gcc", "-x", "c", "-g", "-Wl,--build-id=sha1", "-o", exe, "-"],
                           input=f"int main(void) {{ return {index}; }}\n", text=True, check=True)
            subprocess.run(["objcopy", "--only-keep-debug", exe, str(exe)+".dbg"], check=True)
            subprocess.run(["objcopy", "--strip-debug", exe], check=True)

    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.tmp = Path(temporary.name)
        cli = self.tmp / "docker"
        cli.write_text(DOCKER)
        cli.chmod(0o700)
        self.images = {}
        self.debug = {}
        for image, (folder, binary) in zip((HUB, AGENT), PAIRS):
            self.images[image] = {"Config": {
                "Entrypoint": ["./"+binary], "WorkingDir": "/app",
                "Env": ["LANG=C", "CORVUS_BUILD="+BUILD],
            }}
            src = Path(self.build.name) / binary
            shutil.copy2(src, self.tmp / binary)
            dbg = self.tmp / "debug" / folder / (binary + ".dbg")
            dbg.parent.mkdir(parents=True)
            shutil.copy2(str(src)+".dbg", dbg)
            self.debug[image] = dbg

    def gate(self, ok=False, **extra):
        (self.tmp / "images.json").write_text(json.dumps(self.images))
        env = dict(PATH=f"{self.tmp}:/usr/bin:/bin", HOME=str(self.tmp), TMPDIR=str(self.tmp),
                   LC_ALL="C", HUB_IMAGE=HUB, AGENT_IMAGE=AGENT, EXPECTED=BUILD)
        env.update(extra)
        result = subprocess.run(["bash", SCRIPT], cwd=self.tmp, env=env,
                                capture_output=True, text=True, timeout=15)
        self.assertFalse((self.tmp / "unexpected").exists(), result.stderr)
        self.assertEqual(ok, result.returncode == 0, result.stdout + result.stderr)
        for cid in ("1"*64, "2"*64):
            self.assertFalse((self.tmp / cid).exists(), "Leaked Docker fixture " + cid)
        log = self.tmp / "calls"
        return [json.loads(line) for line in log.read_text().splitlines()] if log.exists() else []

    def test_matching_pairs(self):
        calls = self.gate(ok=True)
        for i, (image, binary) in enumerate(((HUB, "Corvus.Api"), (AGENT, "Corvus.Agent")), 1):
            self.assertIn(["pull", image], calls)
            self.assertIn(["image", "inspect", image], calls)
            self.assertIn(["create", image], calls)
            self.assertIn(["cp", str(i)*64 + ":/app/" + binary], [c[:2] for c in calls])

    def test_other_build_symbols(self):
        shutil.copy2(self.debug[HUB], self.debug[AGENT])
        self.gate()

    def test_matching_id_without_debug_info(self):
        shutil.copy2(self.tmp / "Corvus.Api", self.debug[HUB])
        self.gate()

    def test_missing_symbol_file(self):
        self.debug[AGENT].unlink()
        self.gate()

    def test_no_build_id_on_either_side(self):
        for file in (self.tmp / "Corvus.Api", self.debug[HUB]):
            subprocess.run(["objcopy", "--remove-section=.note.gnu.build-id", file], check=True)
        self.gate()

    def test_symbol_file_cannot_replace_executable(self):
        binary = self.tmp / "Corvus.Agent"
        shutil.copy2(self.debug[AGENT], binary)
        binary.chmod(0o755)
        self.gate()

    def test_non_executable_payload(self):
        (self.tmp / "Corvus.Agent").chmod(0o600)
        self.gate()

    def test_wrong_entrypoint(self):
        self.images[HUB]["Config"]["Entrypoint"] = ["./Corvus.Agent"]
        self.gate()

    def test_wrong_working_directory(self):
        self.images[AGENT]["Config"]["WorkingDir"] = "/other"
        self.gate()

    def test_stale_build(self):
        self.images[AGENT]["Config"]["Env"] = ["CORVUS_BUILD="+BUILD+"9"]
        self.gate()

    def test_conflicting_build_variables(self):
        self.images[HUB]["Config"]["Env"].append("CORVUS_BUILD=stale")
        self.gate()

    def test_mutable_reference(self):
        calls = self.gate(HUB_IMAGE="ghcr.io/brhnshn/corvus:latest")
        self.assertEqual([], calls)

    def test_failed_copy_cleans_up(self):
        calls = self.gate(FAIL_COPY="Corvus.Agent")
        self.assertIn(["create", AGENT], calls)
        self.assertIn(["rm", "-v", "2"*64], calls)


if __name__ == "__main__":
    unittest.main()
