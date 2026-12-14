param(
    [Parameter(Mandatory = $true)][string]$ReleaseExe,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\build\release-inputs')
)

$ErrorActionPreference = 'Stop'
$executable = (Get-Item -LiteralPath $ReleaseExe).FullName
$destination = New-Item -ItemType Directory -Force -Path $OutputDirectory
$assembly = [Reflection.Assembly]::LoadFile($executable)
$names = 'payload.zip', 'flowseal.zip', 'flowseal.version'
foreach ($name in $names) {
    if ($name -notin $assembly.GetManifestResourceNames()) { throw "Missing embedded resource: $name" }
    if (Test-Path -LiteralPath (Join-Path $destination.FullName $name)) {
        throw "The output already contains $name. Choose an empty output directory."
    }
}

foreach ($name in $names) {
    $stream = $assembly.GetManifestResourceStream($name)
    try {
        $file = [IO.File]::Open((Join-Path $destination.FullName $name), [IO.FileMode]::CreateNew)
        try { $stream.CopyTo($file) } finally { $file.Dispose() }
    } finally { $stream.Dispose() }
}

Get-ChildItem -LiteralPath $destination.FullName -File | Where-Object Name -In $names
