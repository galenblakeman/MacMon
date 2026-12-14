import os
import pathlib
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = pathlib.Path(__file__).resolve().parents[2]
SPARKLE = ROOT / "artifacts/sparkle/2.10.1/Sparkle.framework"


@unittest.skipUnless(sys.platform == "darwin" and SPARKLE.is_dir(),
                     "Requires macOS and bootstrapped Sparkle")
class NativeBuildTests(unittest.TestCase):
    def test_update_bridge_loads_in_development_and_bundle_workers(self):
        # Load in a fresh process, without the GUI or a global framework search path.
        # The missing bundle-relative Sparkle dependency previously broke every test.
        with tempfile.TemporaryDirectory(prefix="macmon-native-build-") as temporary:
            root = pathlib.Path(temporary)
            output = root / "development"
            environment = {key: value for key, value in os.environ.items()
                           if not key.startswith("DYLD_")}
            environment["MACMON_ENABLE_UPDATES"] = "1"

            def build():
                subprocess.run(["bash", str(ROOT / "tools/build-native.sh"), str(output)],
                               cwd=ROOT, env=environment, check=True, capture_output=True,
                               text=True, timeout=120)

            def load(library):
                subprocess.run([sys.executable, "-c",
                                "import ctypes,sys; bridge=ctypes.CDLL(sys.argv[1]); "
                                "assert bridge.macmon_perf_thermal() in (0,1,2,3)",
                                str(library)], cwd=root, env=environment, check=True,
                               capture_output=True, text=True, timeout=15)

            build()
            load(output / "libMacMonIntegration.dylib")
            # Incremental builds must restore a missing staged framework too.
            shutil.rmtree(output / "Frameworks")
            build()
            load(output / "libMacMonIntegration.dylib")

            contents = root / "MacMon.app/Contents"
            (contents / "MacOS").mkdir(parents=True)
            shutil.copy2(output / "libMacMonIntegration.dylib", contents / "MacOS")
            shutil.move(str(output / "Frameworks"), contents / "Frameworks")
            load(contents / "MacOS/libMacMonIntegration.dylib")
