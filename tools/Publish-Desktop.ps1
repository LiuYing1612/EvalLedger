[CmdletBinding()]
param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '../artifacts/packages'),
    [ValidateSet('win-x64', 'win-arm64', 'win7-x86', 'win7-x64')]
    [string[]]$Target = @('win-x64', 'win-arm64', 'win7-x86', 'win7-x64')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$stage = [IO.Directory]::CreateDirectory((Join-Path $repo ('artifacts/publish-' + [Guid]::NewGuid().ToString('N')))).FullName
try {
    foreach ($name in $Target) {
        $targetDir = Join-Path $stage $name
        $files = Join-Path $targetDir 'app'
        $rid = $name.Replace('win7-', 'win-')
        $options = @('-r', $rid, '--self-contained', 'true')
        if ($name.StartsWith('win7-')) {
            $options = @('-p:BuildWindows7=true', '-r', $rid, '--self-contained', 'false')
        }
        dotnet publish (Join-Path $repo 'EvalLedger.wpf/EvalLedger.wpf.csproj') -c Release @options --artifacts-path (Join-Path $targetDir 'build') -o $files --nologo -v quiet
        if ($LASTEXITCODE -ne 0) { throw "Failed to publish $name (exit $LASTEXITCODE)." }
        $filename = "EvalLedger-$name.zip"
        $archive = Join-Path $output ($filename + '.' + [Guid]::NewGuid().ToString('N') + '.tmp')
        try {
            [IO.Compression.ZipFile]::CreateFromDirectory($files, $archive)
            $destination = Join-Path $output $filename
            if ([IO.File]::Exists($destination)) { [IO.File]::Replace($archive, $destination, [System.Management.Automation.Language.NullString]::Value) }
            else { [IO.File]::Move($archive, $destination) }
            Write-Output $destination
        } finally { if ([IO.File]::Exists($archive)) { [IO.File]::Delete($archive) } }
    }
} finally {
    $parent = (Resolve-Path -LiteralPath (Join-Path $repo 'artifacts')).Path
    $stagingDirectory = Get-Item -LiteralPath $stage
    if ($stagingDirectory.Parent.FullName -eq $parent -and $stagingDirectory.Name -match '^publish-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $stagingDirectory.FullName -Recurse -Force
    }
}
