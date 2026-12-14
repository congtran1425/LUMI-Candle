"""Apply a checked EF script to LumiCandleDb. Make a backup before upgrading an existing database."""
import json
import os
import re
import subprocess
import sys
from pathlib import Path

if os.geteuid() != 0 or len(sys.argv) != 2:
    raise SystemExit("Run sudo python3 migrate.py /path/to/lumi-migrations.sql from the Compose directory.")
migration = Path(sys.argv[1]).resolve(strict=True)
if not migration.is_file():
    raise SystemExit("Missing migration script.")
config = json.loads(Path("secrets/web.json").read_text())
connection = config["ConnectionStrings"]["DefaultConnection"]
password = re.search(r"(?:^|;)Password=([a-zA-Z0-9!]{32,100})(?:;|$)", connection)
if not password:
    raise SystemExit("Expected the generated web connection string.")

def query(database, sql):
    subprocess.run(["sh", "sqlcmd.sh", "-d", database], check=True, input=sql.encode("utf-8"))

query("master", "IF DB_ID(N'LumiCandleDb') IS NULL EXEC(N'CREATE DATABASE [LumiCandleDb]');\nGO\n")
# The Windows EF tool emits a UTF-8 BOM. Linux sqlcmd treats it as SQL on stdin.
query("LumiCandleDb", migration.read_text(encoding="utf-8-sig"))
query("master", f"""
IF SUSER_ID(N'lumi_web') IS NULL
    CREATE LOGIN [lumi_web] WITH PASSWORD = '{password.group(1)}', DEFAULT_DATABASE = [LumiCandleDb], CHECK_POLICY = ON;
GO
""")
query("LumiCandleDb", """
IF USER_ID(N'lumi_web') IS NULL CREATE USER [lumi_web] FOR LOGIN [lumi_web];
IF IS_ROLEMEMBER('db_datareader', 'lumi_web') <> 1 ALTER ROLE db_datareader ADD MEMBER [lumi_web];
IF IS_ROLEMEMBER('db_datawriter', 'lumi_web') <> 1 ALTER ROLE db_datawriter ADD MEMBER [lumi_web];
GO
SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;
SELECT COUNT(*) AS Products FROM dbo.Products;
SELECT COUNT(*) AS Variants FROM dbo.ProductVariants;
GO
""")
