"""Pull a verified CI artifact from the LUMI deployment branch."""

import hashlib
import json
import os
import re
import stat
import subprocess
import sys
import tempfile
from contextlib import suppress
from http.client import HTTPException
from pathlib import Path
from urllib.error import HTTPError
from urllib.parse import quote, urlencode, urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener
from zipfile import BadZipFile, ZipFile


REPOSITORY = "congtran1425/LUMI-Candle"
DEPLOYMENT_BRANCH = "codex/docker-deployment"
API = f"https://api.github.com/repos/{REPOSITORY}"
INSTALLATION = Path("/srv/pilotc/lumi-candle")
RUNTIME = Path(os.environ.get("LUMI_RELEASE_RUNTIME", INSTALLATION / "runtime"))
RELEASES = Path(os.environ.get("LUMI_RELEASE_DESTINATION", INSTALLATION / "releases" / "ci-deployment"))
STATE = Path("/var/lib/lumi-release")
DEPLOYED = STATE / "deployed-revision"
ROLLOUT = os.environ.get("LUMI_RELEASE_ROLLOUT", "/usr/local/libexec/lumi-rollout-release")
CHUNK_SIZE = 1024 * 1024
MAX_ARCHIVE_SIZE = 1024 * CHUNK_SIZE
MAX_API_RESPONSE = 4 * CHUNK_SIZE


class ReleaseError(Exception):
    pass


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, request, response, code, message, headers, url):
        return None


OPENER = build_opener(NoRedirect())


def github_request(path, token):
    return Request(
        API + path,
        headers={
            "Accept": "application/vnd.github+json",
            "Authorization": f"Bearer {token}",
            "User-Agent": "lumi-release",
            "X-GitHub-Api-Version": "2022-11-28",
        },
    )


def github_json(path, token):
    try:
        with OPENER.open(github_request(path, token), timeout=30) as response:
            body = response.read(MAX_API_RESPONSE + 1)
    except HTTPError as error:
        raise ReleaseError(f"GitHub API returned HTTP {error.code}.") from None
    except (OSError, ValueError, HTTPException):
        raise ReleaseError("Could not read the GitHub API response.") from None

    if len(body) > MAX_API_RESPONSE:
        raise ReleaseError("GitHub API response exceeds the size limit.")
    return json.loads(body)


def deployment_revision(token):
    branch = quote(DEPLOYMENT_BRANCH, safe="")
    reference = github_json(f"/git/ref/heads/{branch}", token)
    commit = reference["object"]
    if (
        reference.get("ref") != f"refs/heads/{DEPLOYMENT_BRANCH}"
        or commit["type"] != "commit"
        or not re.fullmatch(r"[0-9a-f]{40}", commit["sha"])
    ):
        raise ReleaseError("GitHub returned an invalid deployment revision.")
    return commit["sha"]


def select_artifact(revision, token):
    query = urlencode({"branch": DEPLOYMENT_BRANCH, "head_sha": revision, "per_page": 100})
    runs = github_json(f"/actions/workflows/ci.yml/runs?{query}", token)["workflow_runs"]
    name = f"lumi-release-{revision}"
    for run in runs:
        repository = run.get("head_repository") or {}
        if (
            run.get("head_branch") != DEPLOYMENT_BRANCH
            or run.get("head_sha") != revision
            or run.get("event") not in {"push", "workflow_dispatch"}
            or run.get("status") != "completed"
            or run.get("conclusion") != "success"
            or repository.get("full_name", "").lower() != REPOSITORY.lower()
        ):
            continue
        run_id = positive_id(run.get("id"))
        query = urlencode({"name": name, "per_page": 100})
        artifacts = github_json(f"/actions/runs/{run_id}/artifacts?{query}", token)["artifacts"]
        matches = [artifact for artifact in artifacts if artifact.get("name") == name and artifact.get("expired") is False]
        if len(matches) > 1:
            raise ReleaseError("GitHub returned multiple matching release artifacts.")
        if matches:
            return matches[0]
    return None


def positive_id(value):
    if type(value) is not int or value <= 0:
        raise ReleaseError("GitHub returned an invalid workflow or artifact ID.")
    return value


def download_url(artifact_id, token):
    request = github_request(f"/actions/artifacts/{artifact_id}/zip", token)
    try:
        with OPENER.open(request, timeout=30):
            pass
    except HTTPError as error:
        location = error.headers.get("Location")
        if error.code != 302 or not location:
            raise ReleaseError(f"GitHub artifact API returned HTTP {error.code}.") from None
        error.close()
        target = urlsplit(location)
        if target.scheme != "https" or not target.hostname or target.username or target.password:
            raise ReleaseError("GitHub returned an invalid artifact download URL.")
        return location
    except (OSError, ValueError, HTTPException):
        raise ReleaseError("Could not request the GitHub artifact download.") from None
    raise ReleaseError("GitHub did not redirect the artifact download.")


def download_archive(artifact, token, destination):
    artifact_id = positive_id(artifact.get("id"))
    size = artifact.get("size_in_bytes")
    digest = artifact.get("digest")
    if type(size) is not int or not 0 < size <= MAX_ARCHIVE_SIZE:
        raise ReleaseError("GitHub artifact size is outside the allowed range.")
    if digest is not None and not re.fullmatch(r"sha256:[0-9a-f]{64}", digest):
        raise ReleaseError("GitHub returned an invalid artifact digest.")

    # The signed storage URL is a separate request without GitHub authorization.
    request = Request(download_url(artifact_id, token), headers={"User-Agent": "lumi-release"})
    checksum = hashlib.sha256()
    written = 0
    try:
        with OPENER.open(request, timeout=45) as response, destination.open("xb") as archive:
            while chunk := response.read(CHUNK_SIZE):
                written += len(chunk)
                if written > MAX_ARCHIVE_SIZE:
                    raise ReleaseError("Downloaded artifact exceeds the size limit.")
                checksum.update(chunk)
                archive.write(chunk)
    except (OSError, ValueError, HTTPException):
        raise ReleaseError("Could not download the release archive.") from None

    if not written or (digest is not None and digest != f"sha256:{checksum.hexdigest()}"):
        raise ReleaseError("Downloaded artifact failed its GitHub digest check.")


def release_files(revision):
    required = {
        "revision.txt": 128,
        "migrations.txt": 128 * 1024,
        "lumi-migrations.sql": 20 * CHUNK_SIZE,
        f"lumi-candle-{revision[:7]}-linux-amd64.tar.gz": MAX_ARCHIVE_SIZE,
        "SHA256SUMS": 4096,
    }
    optional = {name: 128 * 1024 for name in (
        "compose.yaml", "preview.conf", "README.md", "preview.env", "postgres-compose.yaml", "postgres-README.md",
    )}
    return required, optional


def unpack_archive(archive, destination, revision):
    required, optional = release_files(revision)
    limits = {**required, **optional}
    with ZipFile(archive) as bundle:
        entries = bundle.infolist()
        names = {entry.filename for entry in entries}
        if len(entries) != len(names) or not required.keys() <= names <= limits.keys():
            raise ReleaseError("Artifact contents do not match the expected release files.")
        if sum(entry.file_size for entry in entries) > MAX_ARCHIVE_SIZE:
            raise ReleaseError("Extracted artifact exceeds the size limit.")
        for entry in entries:
            kind = stat.S_IFMT(entry.external_attr >> 16)
            if kind not in {0, stat.S_IFREG} or not 0 < entry.file_size <= limits[entry.filename]:
                raise ReleaseError("Artifact contains an invalid release file.")
            with bundle.open(entry) as source, (destination / entry.filename).open("xb") as output:
                remaining = entry.file_size
                while remaining:
                    chunk = source.read(min(CHUNK_SIZE, remaining))
                    if not chunk:
                        raise ReleaseError("An artifact entry ended unexpectedly.")
                    output.write(chunk)
                    remaining -= len(chunk)
                if source.read(1):
                    raise ReleaseError("An artifact entry exceeds its declared size.")


def verify_release(directory, revision):
    required, optional = release_files(revision)
    limits = {**required, **optional}
    names = {entry.name for entry in directory.iterdir()}
    if not required.keys() <= names <= limits.keys():
        raise ReleaseError("Release directory does not contain the expected files.")
    for name in names:
        info = (directory / name).lstat()
        if not stat.S_ISREG(info.st_mode) or not 0 < info.st_size <= limits[name]:
            raise ReleaseError("Release directory contains an invalid file.")

    expected_names = names - {"SHA256SUMS"}
    hashes = {}
    for line in (directory / "SHA256SUMS").read_text(encoding="ascii").splitlines():
        match = re.fullmatch(r"([0-9a-f]{64}) [ *]([A-Za-z0-9._-]+)", line)
        if not match or match[2] not in expected_names or match[2] in hashes:
            raise ReleaseError("Release checksum manifest is invalid.")
        hashes[match[2]] = match[1]

    if hashes.keys() != expected_names:
        raise ReleaseError("Release checksum manifest is incomplete.")
    if (directory / "revision.txt").read_text(encoding="ascii").strip() != revision:
        raise ReleaseError("Release revision does not match the deployment branch.")
    for name, expected in hashes.items():
        checksum = hashlib.sha256()
        with (directory / name).open("rb") as file:
            while chunk := file.read(CHUNK_SIZE):
                checksum.update(chunk)
        if checksum.hexdigest() != expected:
            raise ReleaseError("Release file failed its checksum check.")


def require_protected_release_path(path):
    info = path.lstat()
    if info.st_uid != 0 or info.st_mode & 0o022 or stat.S_ISLNK(info.st_mode):
        raise ReleaseError("The release path must be owned by root and protected from other writers.")


def stage_release(revision, artifact, token):
    RELEASES.mkdir(mode=0o700, exist_ok=True)
    require_protected_release_path(RELEASES)
    release = RELEASES / revision[:7]
    if release.exists() or release.is_symlink():
        require_protected_release_path(release)
        if not release.is_dir():
            raise ReleaseError("Release destination is not a directory.")
        for path in release.iterdir():
            require_protected_release_path(path)
        verify_release(release, revision)
        return release

    with tempfile.TemporaryDirectory(prefix=".download-", dir=RELEASES) as temporary:
        staging = Path(temporary)
        archive = staging / "artifact.zip"
        payload = staging / "release"
        payload.mkdir(mode=0o700)
        download_archive(artifact, token, archive)
        unpack_archive(archive, payload, revision)
        verify_release(payload, revision)
        payload.rename(release)
    return release


def is_running_revision(revision):
    with suppress(FileNotFoundError):
        if DEPLOYED.read_text(encoding="ascii").strip() == revision:
            container = subprocess.run(
                ["docker", "compose", "ps", "-q", "web"], cwd=RUNTIME,
                capture_output=True, text=True, timeout=30, check=False,
            )
            container_id = container.stdout.strip()
            if container.returncode == 0 and re.fullmatch(r"[0-9a-f]{12,64}", container_id):
                inspected = subprocess.run(
                    ["docker", "inspect", "--format",
                     '{{.State.Running}} {{index .Config.Labels "org.opencontainers.image.revision"}}',
                     container_id],
                    capture_output=True, text=True, timeout=30, check=False,
                )
                return inspected.returncode == 0 and inspected.stdout.strip() == f"true {revision}"
    return False


def save_deployed_revision(revision):
    with tempfile.NamedTemporaryFile(mode="w", encoding="ascii", dir=STATE, delete=False) as marker:
        marker.write(revision + "\n")
    temporary = Path(marker.name)
    try:
        temporary.replace(DEPLOYED)
    finally:
        temporary.unlink(missing_ok=True)


def run():
    credentials = os.environ.get("CREDENTIALS_DIRECTORY")
    token = ""
    if credentials:
        with suppress(FileNotFoundError):
            token = (Path(credentials) / "github.token").read_text(encoding="ascii").strip()
    if not token:
        print("LUMI deployment credentials are unavailable.")
        return
    if not re.fullmatch(r"[A-Za-z0-9_]+", token):
        raise ReleaseError("LUMI deployment credential has an invalid format.")
    deploy(token)


def deploy(token):
    revision = deployment_revision(token)
    if is_running_revision(revision):
        return
    artifact = select_artifact(revision, token)
    if artifact is None:
        print(f"No successful CI release artifact for {DEPLOYMENT_BRANCH} at {revision[:7]} yet.")
        return

    release = stage_release(revision, artifact, token)
    if deployment_revision(token) != revision:
        print(f"Deployment branch changed while preparing {revision[:7]}. Checking again at the next poll.")
        return
    subprocess.run([ROLLOUT, str(release)], check=True)
    save_deployed_revision(revision)
    print(f"LUMI deployed {DEPLOYMENT_BRANCH} at {revision[:7]}.")


if __name__ == "__main__":
    try:
        run()
    except ReleaseError as error:
        print(f"LUMI deployment failed: {error}", file=sys.stderr)
        sys.exit(1)
    except (BadZipFile, KeyError, OSError, RuntimeError, TypeError, ValueError, subprocess.SubprocessError):
        print("LUMI deployment failed while processing the release.", file=sys.stderr)
        sys.exit(1)
