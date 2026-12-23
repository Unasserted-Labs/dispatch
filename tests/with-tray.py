"""Supply the XEmbed panel missing on a bare Xvfb display."""
import subprocess
import sys
from tray_driver import TrayDriver

tray = TrayDriver()
try:
    with subprocess.Popen(sys.argv[1:]) as test:
        tray.wait_for_icon(timeout=60)
        sys.exit(test.wait(timeout=90))
finally:
    tray.close()
