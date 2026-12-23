"""Exercise each public entry point, using the packaged binary if supplied."""
from pathlib import Path
import subprocess
import sys

for name in ("core", "mailbox", "providers", "mcp", "agent", "workspace"):
    subprocess.run([sys.executable, Path(__file__).with_name(name + ".py")], check=True, timeout=180)
