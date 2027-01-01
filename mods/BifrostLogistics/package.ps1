param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$plugin = Get-Item -LiteralPath "$PSScriptRoot/bin/BifrostLogistics.dll"
$version = [System.Reflection.AssemblyName]::GetAssemblyName($plugin.FullName)
if ($version.Name -ne 'BifrostLogistics') { throw 'Unexpected plugin assembly' }
New-Item -ItemType Directory -Force $Destination | Out-Null
$path = Join-Path (Resolve-Path $Destination) 'BifrostLogistics-0.2.0.zip'
$archive = [System.IO.Compression.ZipFile]::Open($path, 'Create')
try {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $archive, $plugin.FullName, 'BepInEx/plugins/BifrostLogistics.dll') | Out-Null
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $archive, "$PSScriptRoot/README.md", 'README-Bifrost.md') | Out-Null
} finally {
    $archive.Dispose()
}
Get-FileHash $path, $plugin.FullName | Select-Object Path, Hash
