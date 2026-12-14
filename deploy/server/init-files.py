"""Prepare a new LUMI server directory once, as root. Never replace existing secrets."""
import json
import os
from pathlib import Path
import secrets

if os.geteuid() != 0 or not Path("compose.yaml").is_file():
    raise SystemExit("Run with sudo in the LUMI server directory.")
if any(os.path.lexists(name) for name in ("sql-data", "keys", "secrets", "product-images", "review-images")):
    raise SystemExit("Existing LUMI files found. Keep the existing keys and credentials.")
os.umask(0o077)
for name, uid in [("sql-data", 10001), ("keys", 1654), ("product-images", 1654), ("review-images", 1654), ("secrets", 0)]:
    os.mkdir(name, 0o700)
    os.chown(name, uid, uid)

def write_secret(name, content, uid):
    with open(Path("secrets") / name, "x", encoding="utf-8") as stream:
        stream.write(content)
        os.fchown(stream.fileno(), uid, uid)
        os.fchmod(stream.fileno(), 0o400)

write_secret("sql_admin", "Sa!" + secrets.token_hex(24) + "5d", 10001)
connection = (
    "Server=sql,1433;Database=LumiCandleDb;User ID=lumi_web;"
    "Encrypt=True;TrustServerCertificate=True;MultipleActiveResultSets=True;"
    "Password=Web!" + secrets.token_hex(24) + "7x"
)
write_secret("web.json", json.dumps({"ConnectionStrings": {"DefaultConnection": connection}}), 1654)
