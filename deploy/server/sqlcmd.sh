#!/bin/sh
set -eu
# Run on the host in the Compose directory. Never pass credentials on the command line.
exec docker compose exec -T sql /bin/sh -ec '
    export SQLCMDPASSWORD="$(cat /run/secrets/sql_admin)"
    exec /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -b -I -l 15 -x "$@"
' sh "$@"
