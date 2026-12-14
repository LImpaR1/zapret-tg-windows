param(
    [string]$PayloadPath = (Join-Path $PSScriptRoot 'payload.zip'),
    [string]$OutputPath = (Join-Path $PSScriptRoot 'ZapretTG.exe'),
    [string]$ZapretZip,
    [string]$ZapretVersion,
    [switch]$Quiet
)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$payload = (Get-Item -LiteralPath $PayloadPath).FullName
$source = Join-Path $PSScriptRoot 'src'
$stamp = [DateTime]::UtcNow
$fileVersion = '{0}.{1}.{2}.{3}' -f $stamp.Year,$stamp.Month,$stamp.Day,([int][Math]::Floor($stamp.TimeOfDay.TotalSeconds/2))
$generated = Join-Path ([IO.Path]::GetTempPath()) ('zapret-build-' + [guid]::NewGuid().ToString('N') + '.cs')
$references = @(
    'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.ServiceProcess.dll',
    'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.IO.Compression.dll',
    'System.IO.Compression.FileSystem.dll'
) | ForEach-Object { "/reference:$_" }
$files = @(Get-ChildItem -LiteralPath $source -Filter '*.cs' -File | Where-Object Name -ne 'BuildVersion.cs' | Select-Object -ExpandProperty FullName)
$exe = [IO.Path]::GetFullPath($OutputPath)
$archiveResources = @()
$versionResource = $null
if ($ZapretZip) {
    if ($ZapretVersion -notmatch '^v?\d+(?:\.\d+){1,3}(?:[-.][A-Za-z0-9.]+)?$') { throw 'Укажите версию архива Zapret.' }
    $archive = (Get-Item -LiteralPath $ZapretZip).FullName
    $versionResource = Join-Path ([IO.Path]::GetTempPath()) ('zapret-version-' + [guid]::NewGuid().ToString('N') + '.txt')
    $archiveResources += "/resource:$archive,flowseal.zip"
    $archiveResources += "/resource:$versionResource,flowseal.version"
} elseif ($ZapretVersion) {
    throw 'Для встроенной версии Zapret требуется ZIP.'
}
function Get-StreamHash([IO.Stream]$stream) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($stream)) }
    finally { $sha.Dispose() }
}
$bridge = Join-Path $source 'embedded\unified_bridge.py'
$embeddedPayload = $payload
if (Test-Path -LiteralPath $bridge) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($payload)
    try {
        $entry = $zip.GetEntry('unified_bridge.py')
        $embeddedHash = $null
        if ($entry) {
            $inputStream = $entry.Open()
            try { $embeddedHash = Get-StreamHash $inputStream }
            finally { $inputStream.Dispose() }
        }
    }
    finally { $zip.Dispose() }
    $inputStream = [IO.File]::OpenRead($bridge)
    try { $sourceHash = Get-StreamHash $inputStream }
    finally { $inputStream.Dispose() }
    if ($embeddedHash -ne $sourceHash) {
        $embeddedPayload = Join-Path ([IO.Path]::GetTempPath()) ('zapret-build-' + [guid]::NewGuid().ToString('N') + '.zip')
    }
}
try {
    [IO.File]::WriteAllText($generated, ('[assembly: System.Reflection.AssemblyFileVersion("' + $fileVersion + '")]'))
    if ($versionResource) { [IO.File]::WriteAllText($versionResource, $ZapretVersion) }
    if ($embeddedPayload -ne $payload) {
        Copy-Item -LiteralPath $payload -Destination $embeddedPayload
        $zip = [IO.Compression.ZipFile]::Open($embeddedPayload, [IO.Compression.ZipArchiveMode]::Update)
        try {
            $old = $zip.GetEntry('unified_bridge.py')
            if ($old) { $old.Delete() }
            $entry = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $bridge, 'unified_bridge.py')
            $entry.LastWriteTime = [DateTimeOffset]::new(1980, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
        }
        finally { $zip.Dispose() }
    }
    & $compiler /nologo /utf8output /target:winexe /platform:x64 /optimize+ /codepage:65001 "/out:$exe" "/win32icon:$source\Zapret.ico" "/win32manifest:$source\app.manifest" "/resource:$embeddedPayload,payload.zip" @archiveResources @references @files $generated
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось собрать ZapretTG.exe.' }
}
finally {
    [IO.File]::Delete($generated)
    if ($versionResource) { [IO.File]::Delete($versionResource) }
    if ($embeddedPayload -ne $payload -and [IO.File]::Exists($embeddedPayload)) {
        [IO.File]::Delete($embeddedPayload)
    }
}
if (!$Quiet) { Get-Item -LiteralPath $exe }
