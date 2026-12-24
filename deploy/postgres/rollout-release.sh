#!/usr/bin/env bash
set -euo pipefail
umask 077

fail() { printf 'LUMI PostgreSQL rollout: %s\n' "$*" >&2; exit 1; }

# The release downloader has verified the artifact and its manifest.
[[ $(id -u) -eq 0 && $# -eq 1 && $1 == /* && -d $1 ]] || fail 'Provide the verified release directory as root.'
release=$1
revision=$(<"$release/revision.txt")
[[ $revision =~ ^[0-9a-f]{40}$ ]] || fail 'Invalid release revision.'
target="lumi-candle:${revision:0:7}"
[[ -f "$release/postgres-compose.yaml" ]] || fail 'Expected a PostgreSQL release.'
cd /srv/lumi-candle-postgres
unset LUMI_IMAGE COMPOSE_FILE COMPOSE_PROJECT_NAME COMPOSE_ENV_FILES
compose() { docker compose -p lumi-vps "$@"; }
database() { compose exec -T postgres "$@"; }
exec 9>.rollout.lock
flock -n 9 || fail 'A LUMI rollout is already in progress.'

work=$(mktemp -d .rollout.XXXXXXXX)
cp -- .env "$work/previous.env"
restore_web=false
finish() {
    local status=$?
    trap - EXIT
    if [[ $status -ne 0 && $restore_web == true ]]; then
        install -m 0600 "$work/previous.env" .env
        compose up -d --no-deps web || printf 'Could not restart the previous web container.\n' >&2
    fi
    rm -f -- "$work/previous.env" "$work/next.env" "$work/current.txt" "$work/body"
    rmdir -- "$work"
    exit "$status"
}
trap finish EXIT

database_name=$(sed -n 's/^POSTGRES_DB=//p' .env)
[[ $database_name =~ ^[a-z][a-z0-9_]*$ ]] || fail 'Invalid PostgreSQL database name.'
schema_history() {
    database psql -U lumi_db_admin -d "$database_name" --no-psqlrc -Atq -v ON_ERROR_STOP=1 \
        -c 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" COLLATE "C"'
}
schema_history >"$work/current.txt"
target_history="$release/migrations.txt"
cmp -s "$work/current.txt" <(head -n "$(wc -l <"$work/current.txt")" "$target_history") ||
    fail 'The release does not extend the running PostgreSQL migration history.'

docker load -i "$release/lumi-candle-${revision:0:7}-linux-amd64.tar.gz"
[[ $(docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.revision"}}' "$target") == "$revision" ]] ||
    fail 'Unexpected image revision.'
sed "s/^LUMI_IMAGE=.*/LUMI_IMAGE=$target/" .env >"$work/next.env"
compose --env-file "$work/next.env" config -q

restore_web=true
if ! cmp -s "$work/current.txt" "$target_history"; then
    compose stop web
    install -d -m 0700 backups
    backup="backups/pre-${revision:0:7}-$(date -u +%Y%m%dT%H%M%SZ).dump"
    database pg_dump -U lumi_db_admin -d "$database_name" -Fc >"$backup"
    database pg_restore --list <"$backup" >/dev/null
    database psql -U lumi_db_admin -d "$database_name" --no-psqlrc -v ON_ERROR_STOP=1 -q <"$release/lumi-migrations.sql"
    schema_history >"$work/current.txt"
    cmp -s "$work/current.txt" "$target_history" || fail 'PostgreSQL migration history differs from the release.'
fi
install -m 0600 "$work/next.env" .env
compose up -d --no-deps web
base=http://127.0.0.1:17230
smoke_page() {
    local path=$1 attempt
    for attempt in {1..12}; do
        if curl --fail --silent --max-time 8 --output "$work/body" "$base$path" && [[ -s "$work/body" ]]; then
            return
        fi
        sleep 1
    done
    fail "Could not verify $path on the new web container."
}
for path in /Home/Products /Home/CheckoutCatalog /css/site.css /images/lumi/banner.jpg; do
    smoke_page "$path"
done
restore_web=false
printf 'LUMI PostgreSQL deployed %s.\n' "$revision"
