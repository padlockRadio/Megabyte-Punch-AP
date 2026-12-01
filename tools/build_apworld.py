"""Zip apworld/megabyte_punch into dist/megabyte_punch.apworld."""
import os, zipfile
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
src = os.path.join(root, "apworld", "megabyte_punch")
dist = os.path.join(root, "dist"); os.makedirs(dist, exist_ok=True)
out = os.path.join(dist, "megabyte_punch.apworld")
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for d, dirs, files in os.walk(src):
        dirs[:] = [x for x in dirs if x != "__pycache__"]
        for f in files:
            if f.endswith(".pyc"): continue
            full = os.path.join(d, f)
            z.write(full, os.path.join("megabyte_punch", os.path.relpath(full, src)))
print(out)
