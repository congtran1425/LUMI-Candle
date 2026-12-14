#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
umask 077

fail() { printf 'LUMI rollout: %s\n' "$*" >&2; exit 1; }

[[ $(id -u) -eq 0 ]] || fail 'Run this script as root.'
command -v curl >/dev/null || fail 'Install curl before deploying LUMI.'
[[ $# -eq 1 || $# -eq 2 ]] || fail 'Usage: rollout-release.sh /absolute/release-directory [--image-loaded]'
release=$1
image_loaded=false
if [[ $# -eq 2 ]]; then
    [[ $2 == --image-loaded ]] || fail "Unknown option: $2"
    image_loaded=true
fi
[[ $release == /* && -d $release && $(realpath -e -- "$release") == "$release" ]] ||
    fail 'Choose an existing canonical absolute release directory.'

# CI delivery must authenticate the workflow and deployment revision before invoking this script.
declare -A release_files=()
entry_pattern='^([a-fA-F0-9]{64}) [ *]([a-zA-Z0-9][a-zA-Z0-9._-]*)$'
[[ -f "$release/SHA256SUMS" && ! -L "$release/SHA256SUMS" ]] || fail 'Missing SHA256SUMS.'
while IFS= read -r line || [[ -n $line ]]; do
    line=${line%$'\r'}
    [[ $line =~ $entry_pattern ]] || fail 'Invalid checksum manifest entry.'
    name=${BASH_REMATCH[2]}
    [[ -f "$release/$name" && ! -L "$release/$name" && ! ${release_files[$name]+present} ]] ||
        fail "Invalid or duplicate release file: $name"
    release_files[$name]=1
done < "$release/SHA256SUMS"
for name in revision.txt migrations.txt lumi-migrations.sql; do
    [[ ${release_files[$name]+present} ]] || fail "Missing checksum for $name."
done
(cd -- "$release" && sha256sum --quiet --strict -c SHA256SUMS)

revision=$(<"$release/revision.txt")
revision=${revision%$'\r'}
[[ $revision =~ ^[0-9a-f]{40}$ ]] || fail 'Invalid release revision.'
short=${revision:0:7}
image="lumi-candle:$short"
archive="lumi-candle-$short-linux-amd64.tar.gz"
if [[ $image_loaded == false && ! ${release_files[$archive]+present} ]]; then
    fail "Missing verified Docker archive: $archive"
fi

runtime=/srv/pilotc/lumi-candle/runtime
cd -- "$runtime"
unset LUMI_IMAGE COMPOSE_FILE COMPOSE_PROJECT_NAME COMPOSE_ENV_FILES
[[ -f .env && ! -L .env && -f compose.yaml && ! -L compose.yaml ]] || fail 'Production configuration is unavailable.'
lock=.checkout-rollout.lock
[[ ! -L $lock ]] || fail 'Release lock must not be a symbolic link.'
if [[ ! -e $lock ]] && (set -o noclobber; : > "$lock") 2>/dev/null; then
    chown --reference=.env -- "$lock"
fi
exec 9<>"$lock"
flock -n 9 || fail 'Another LUMI rollout holds the release lock.'

old_image=$(sed -n 's/^LUMI_IMAGE=//p' .env)
public_host=$(sed -n 's/^PUBLIC_HOST=//p' .env)
[[ $old_image =~ ^lumi-candle:[0-9a-f]{7,40}$ ]] || fail 'Unexpected current LUMI_IMAGE.'
[[ $public_host =~ ^[a-zA-Z0-9.-]+$ && $public_host == *.* ]] || fail 'Unexpected PUBLIC_HOST.'

compose() { docker compose --file compose.yaml --env-file .env "$@"; }
oci_revision() { docker image inspect --format '{{index .Config.Labels "org.opencontainers.image.revision"}}' "$1"; }
schema_history() {
    sh sqlcmd.sh -d LumiCandleDb -h -1 -W -Q \
        'SET NOCOUNT ON; SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;' |
        sed -e 's/\r$//' -e '/^[[:space:]]*$/d'
}
sql_is_healthy() {
    [[ $(compose ps -q sql) == "$sql" && $(docker inspect --format '{{.State.Health.Status}}' "$sql") == healthy ]]
}

smoke_page() {
    local base=$1 path=$2 expected=$3 marker=$4 attempts=$5 result status redirect attempt
    for ((attempt=1; attempt<=attempts; attempt++)); do
        if result=$(curl --silent --show-error --max-time 6 --output "$work/body" \
            --header 'Cache-Control: no-cache' --user-agent 'LumiReleaseSmoke/1.0' \
            --write-out '%{http_code} %{redirect_url}' "$base$path?release=$revision"); then
            status=${result%% *}
            redirect=${result#* }
            if [[ $status == "$expected" ]]; then
                if [[ $status == 302 ]]; then
                    [[ $redirect == "$base/Home/SignIn"* ]] && return
                elif [[ -z $marker ]] || grep -Fq -- "$marker" "$work/body"; then
                    return
                fi
            fi
        fi
        if ((attempt < attempts)); then sleep 1; fi
    done
    printf 'Smoke check failed for %s%s (expected HTTP %s)\n' "$base" "$path" "$expected" >&2
    return 1
}

smoke_asset() {
    local base=$1 path=$2 mime=$3 result
    if result=$(curl --silent --show-error --max-time 6 --retry 1 --output "$work/body" \
        --header 'Cache-Control: no-cache' --write-out '%{http_code} %{content_type}' \
        "$base$path?release=$revision") && [[ $result == "200 $mime"* && -s "$work/body" ]]; then
        return
    fi
    printf 'Static asset check failed for %s%s (expected nonempty %s)\n' "$base" "$path" "$mime" >&2
    return 1
}

smoke_release() {
    local base=$1
    smoke_page "$base" / 200 '' 12 &&
    smoke_asset "$base" /lib/bootstrap/dist/css/bootstrap.min.css text/css &&
    smoke_asset "$base" /lib/bootstrap/dist/js/bootstrap.bundle.min.js text/javascript &&
    smoke_asset "$base" /images/lumi/banner.jpg image/jpeg &&
        smoke_page "$base" /Home/SignUp 200 'name="Phone"' 2 &&
        smoke_page "$base" /Home/Checkout 200 'id="checkout"' 2 &&
        smoke_page "$base" /Home/Account 302 '' 2
}

sql=$(compose ps -q sql)
live_web=$(compose ps -q web)
[[ -n $sql && -n $live_web ]] || fail 'Expected web and SQL containers are not running.'
[[ $(docker inspect --format '{{.Config.Image}}' "$live_web") == "$old_image" ]] ||
    fail 'The running web container differs from .env.'
old_image_id=$(docker inspect --format '{{.Image}}' "$live_web")
sql_is_healthy || fail 'The LUMI SQL container is unhealthy.'
systemctl is-active --quiet cloudflared-lumi.service || fail 'The LUMI tunnel is inactive.'

work=$(mktemp -d -- "$runtime/.rollout.XXXXXXXX")
recovery_needed=false
cleanup() {
    local status=$?
    trap - EXIT INT TERM
    if ((status != 0)) && [[ $recovery_needed == true ]]; then
        printf 'Restoring the previous web image %s. Database backup remains available.\n' "$old_image" >&2
        current_env_digest=$(sha256sum -- .env | cut -d ' ' -f 1) || current_env_digest=
        if [[ $current_env_digest == "$old_env_digest" || $current_env_digest == "$next_env_digest" ]] &&
            [[ $(docker image inspect --format '{{.Id}}' "$old_image") == "$old_image_id" ]] &&
            cp --preserve=mode,ownership -- "$work/original.env" "$work/rollback.env" &&
            mv -f -- "$work/rollback.env" .env &&
            compose up -d --no-deps web &&
            smoke_page 'http://127.0.0.1:17230' / 200 '' 12; then
            printf 'Previous web image is responding.\n' >&2
        else
            printf 'Automatic web recovery failed. Original env is in %s/original.env.\n' "$work" >&2
            exit "$status"
        fi
    fi
    rm -f -- "$work"/{body,target-history,current-history,original.env,next.env,rollback.env}
    rmdir -- "$work"
    exit "$status"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

sed -e 's/\r$//' -e '/^[[:space:]]*$/d' "$release/migrations.txt" > "$work/target-history"
[[ -s "$work/target-history" ]] && sort -cu "$work/target-history" ||
    fail 'Expected a sorted, nonempty migration manifest.'
if grep -Evq '^[0-9]{14}_[A-Za-z][A-Za-z0-9]*$' "$work/target-history"; then
    fail 'Invalid migration ID in the target history.'
fi
schema_history > "$work/current-history"
[[ -s "$work/current-history" ]] || fail 'The live database has no migration history.'
current_count=$(wc -l < "$work/current-history")
head -n "$current_count" "$work/target-history" | cmp -s - "$work/current-history" ||
    fail 'The live migration history diverges from the release.'

if [[ $image == "$old_image" ]]; then
    [[ $(oci_revision "$old_image_id") == "$revision" ]] || fail 'Image tag collision with the current release.'
    cmp -s "$work/current-history" "$work/target-history" || fail 'Current web revision has an incomplete database schema.'
    smoke_release 'http://127.0.0.1:17230'
    smoke_release "https://$public_host"
    printf 'Already running %s\n' "$revision"
    exit 0
fi

if [[ $image_loaded == false ]]; then
    docker image load --input "$release/$archive"
fi
[[ $(oci_revision "$image") == "$revision" ]] || fail 'Docker image revision does not match the release.'
new_image_id=$(docker image inspect --format '{{.Id}}' "$image")
cp --preserve=mode,ownership -- .env "$work/original.env"
cp --preserve=mode,ownership -- .env "$work/next.env"
sed "s/^LUMI_IMAGE=.*/LUMI_IMAGE=$image/" "$work/original.env" > "$work/next.env"
old_env_digest=$(sha256sum -- "$work/original.env" | cut -d ' ' -f 1)
next_env_digest=$(sha256sum -- "$work/next.env" | cut -d ' ' -f 1)
docker compose --file compose.yaml --env-file "$work/next.env" config -q
cmp -s .env "$work/original.env" || fail 'Production configuration changed during preparation.'
[[ $(compose ps -q web) == "$live_web" ]] && sql_is_healthy || fail 'Production containers changed during preparation.'

recovery_needed=true
if ! cmp -s "$work/current-history" "$work/target-history"; then
    # A migration must be compatible with the previous web image for web-only rollback.
    compose stop web
    compose exec -T sql mkdir -p /var/opt/mssql/backup
    backup="/var/opt/mssql/backup/LumiCandleDb-before-$short-$(date -u +%Y%m%dT%H%M%S%NZ).bak"
    sh sqlcmd.sh -d master -Q "BACKUP DATABASE [LumiCandleDb] TO DISK=N'$backup' WITH COPY_ONLY,CHECKSUM; RESTORE VERIFYONLY FROM DISK=N'$backup' WITH CHECKSUM;"
    printf 'Verified database backup %s\n' "$backup"
    python3 migrate.py "$release/lumi-migrations.sql"
    schema_history > "$work/current-history"
    cmp -s "$work/current-history" "$work/target-history" || fail 'Database migration history does not match the release.'
fi

cmp -s .env "$work/original.env" || fail 'Production configuration changed before cutover.'
mv -f -- "$work/next.env" .env
compose up -d --no-deps web
live_web=$(compose ps -q web)
[[ -n $live_web && $(docker inspect --format '{{.Image}}' "$live_web") == "$new_image_id" ]] ||
    fail 'The web container does not use the release image.'
sql_is_healthy || fail 'The SQL container was replaced or is unhealthy.'
systemctl is-active --quiet cloudflared-lumi.service || fail 'The LUMI tunnel is inactive after cutover.'
smoke_release 'http://127.0.0.1:17230'
smoke_release "https://$public_host"
recovery_needed=false
printf 'Deployed %s, web %s, SQL %s\n' "$revision" "$live_web" "$sql"
