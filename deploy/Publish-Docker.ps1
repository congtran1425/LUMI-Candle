#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$ContextOnly
)

$ErrorActionPreference = 'Stop'
function Assert-LastCommand {
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code $LASTEXITCODE." }
}

$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $destination) { throw "Choose a new output directory: $destination" }
$context = Join-Path $destination 'context'
$web = Join-Path $context 'web'
$source = Join-Path $destination 'source'
$zip = Join-Path $destination 'source.zip'

Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $revision = git rev-parse --verify HEAD
    Assert-LastCommand
    $short = $revision.Substring(0, 7)
    $tag = "lumi-candle:$short"

    # Only ship application files from the commit, never local SMTP settings, uploads or test output.
    New-Item -ItemType Directory -Path $context | Out-Null
    $sourcePaths = @('LUMI Candle.csproj', '.config/dotnet-tools.json', 'Program.cs', 'appsettings.json',
        'Controllers', 'Data', 'PostgresMigrations', 'Models', 'Services', 'Views', 'wwwroot')
    $sourcePaths += @(git ls-tree --name-only $revision -- ViewComponents)
    Assert-LastCommand
    git archive --format=zip --output=$zip $revision -- @sourcePaths
    Assert-LastCommand
    Expand-Archive -LiteralPath $zip -DestinationPath $source
    dotnet publish (Join-Path $source 'LUMI Candle.csproj') -c Release -r linux-x64 --no-self-contained -p:UseAppHost=false -p:DebugType=None -o $web
    Assert-LastCommand
    if (!(Test-Path -LiteralPath (Join-Path $web 'libSkiaSharp.so') -PathType Leaf)) {
        throw 'Missing native Linux image library in the published application.'
    }
    Get-Content -LiteralPath (Join-Path $source 'appsettings.json') -Raw | ConvertFrom-Json |
        Select-Object Database, Logging, AllowedHosts, CustomerChat | ConvertTo-Json -Depth 10 |
        Set-Content -LiteralPath (Join-Path $web 'appsettings.json') -Encoding utf8NoBOM
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Dockerfile') -Destination $context
    Set-Content -LiteralPath (Join-Path $destination 'revision.txt') -Value $revision -Encoding ascii
    if ($ContextOnly) {
        Write-Host "$tag  $context"
        return
    }

    $release = Join-Path $destination 'release'
    New-Item -ItemType Directory -Path $release | Out-Null
    Push-Location $source
    try {
        dotnet tool restore
        Assert-LastCommand
        dotnet ef migrations script --idempotent --configuration Release --output (Join-Path $release 'lumi-migrations.sql')
        Assert-LastCommand
        $migrationOutput = dotnet ef migrations list --no-connect --json --prefix-output --configuration Release --no-build
        Assert-LastCommand
        $migrationJson = ($migrationOutput | Where-Object { $_.StartsWith('data:') } |
            ForEach-Object { $_.Substring(5) }) -join "`n"
        $migrationIds = [string[]]@((ConvertFrom-Json -InputObject $migrationJson -ErrorAction Stop).id)
        if ($migrationIds.Count -eq 0 -or ($migrationIds -notmatch '^\d{14}_[a-zA-Z0-9_]+$')) {
            throw 'Could not read the migration IDs from the compiled application.'
        }
        [Array]::Sort($migrationIds, [StringComparer]::Ordinal)
        [IO.File]::WriteAllText((Join-Path $release 'migrations.txt'), ($migrationIds -join "`n") + "`n")
    }
    finally { Pop-Location }

    docker build --platform linux/amd64 --build-arg "REVISION=$revision" --tag $tag $context
    Assert-LastCommand
    # Open representative published assets as the image's default non-root user.
    $verifyStaticFiles = @'
set -eu
test "$(id -u)" -ne 0
for asset in css/site.css css/home.css js/home.js images/lumi/banner.jpg images/lumi/logo.jpg; do
    test -s "/app/wwwroot/$asset"
    head -c 1 "/app/wwwroot/$asset" >/dev/null
done
'@
    docker run --rm --entrypoint /bin/sh $tag -c ($verifyStaticFiles -replace '\r', '')
    Assert-LastCommand

    $tar = Join-Path $destination 'image.tar'
    docker image save --output $tar $tag
    Assert-LastCommand
    $archive = Join-Path $release "lumi-candle-$short-linux-amd64.tar.gz"
    $sourceStream = [IO.File]::OpenRead($tar)
    try {
        $output = [IO.Compression.GZipStream]::new([IO.File]::Create($archive), [IO.Compression.CompressionLevel]::Fastest)
        try { $sourceStream.CopyTo($output) } finally { $output.Dispose() }
    }
    finally { $sourceStream.Dispose() }
    foreach ($name in 'compose.yaml', 'preview.conf', 'README.md') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $release
    }
    $postgresRelease = Join-Path $release 'postgres'
    New-Item -ItemType Directory -Path $postgresRelease | Out-Null
    foreach ($name in 'compose.yaml', 'README.md') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "postgres/$name") -Destination $postgresRelease
    }
    Copy-Item -LiteralPath (Join-Path $destination 'revision.txt') -Destination $release
    "LUMI_IMAGE=$tag", 'LUMI_WEB_ENV=./preview.conf' |
        Set-Content -LiteralPath (Join-Path $release 'preview.env') -Encoding ascii
    $checksums = Get-ChildItem -LiteralPath $release -File -Recurse | Sort-Object FullName | ForEach-Object {
        $relativePath = [IO.Path]::GetRelativePath($release, $_.FullName).Replace('\', '/')
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $relativePath
    }
    [IO.File]::WriteAllText((Join-Path $release 'SHA256SUMS'), ($checksums -join "`n") + "`n")
    Write-Host "$tag  $release"
}
finally {
    Pop-Location
}
