param(
    [Parameter(Mandatory)][string]$Managed,
    [Parameter(Mandatory)][string]$BepInEx
)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path (Split-Path (Get-Command dotnet).Source) "sdk/$(dotnet --version)/Roslyn/bincore/csc.dll"
$refs = foreach ($name in @('mscorlib','System','System.Core','netstandard','UnityEngine','UnityEngine.CoreModule','UnityEngine.PhysicsModule','UnityEngine.AssetBundleModule','assembly_valheim','assembly_utils','assembly_guiutils')) {
    (Resolve-Path (Join-Path $Managed "$name.dll")).Path
}
$refs += (Resolve-Path "$BepInEx/core/BepInEx.dll").Path
$refs += (Resolve-Path "$BepInEx/plugins/Jotunn.dll").Path
$argsRef = $refs | ForEach-Object { "/reference:$_" }
$src = (Get-ChildItem "$PSScriptRoot/src" -Filter '*.cs').FullName
New-Item -ItemType Directory -Force "$PSScriptRoot/bin" | Out-Null
dotnet $compiler /nologo /target:library /nostdlib /deterministic /optimize "/out:$PSScriptRoot/bin/BifrostLogistics.dll" @argsRef @src
if ($LASTEXITCODE) { throw "Compilation failed ($LASTEXITCODE)" }
