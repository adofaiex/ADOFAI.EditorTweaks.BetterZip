param(
    [Parameter(Mandatory)] [string] $ModDirectory,
    [Parameter(Mandatory)] [string] $GameDirectory,
    [Parameter(Mandatory)] [string] $AqrAssembly,
    [Parameter(Mandatory)] [string] $TufAssembly
)
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $GameDirectory).Path
$mod = (Resolve-Path -LiteralPath $ModDirectory).Path
$aqr = (Resolve-Path -LiteralPath $AqrAssembly).Path
$tuf = (Resolve-Path -LiteralPath $TufAssembly).Path
$managed = Join-Path $game 'A Dance of Fire and Ice_Data/Managed'
$sdks = Join-Path (Split-Path (Get-Command dotnet).Source) 'sdk'
$sdk = Get-ChildItem $sdks -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$compiler = Join-Path $sdk.FullName 'Roslyn/bincore/csc.dll'
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$refs = @('mscorlib', 'System', 'System.Core') | ForEach-Object { "/r:$framework/$_.dll" }
$scratch = Join-Path ([IO.Path]::GetTempPath()) ("BetterZip-interop-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $scratch | Out-Null
Write-Host "Interop files in $scratch"
Push-Location $scratch
try {
    Copy-Item -LiteralPath $mod -Destination mod -Recurse
    Copy-Item -LiteralPath $aqr -Destination 'AQRLiteHelper.dll'
    Copy-Item -LiteralPath $tuf -Destination 'TUFHelperLite.Core.dll'
    Copy-Item -LiteralPath "$managed/UnityModManager/0Harmony.dll" -Destination .
    python "$PSScriptRoot/fixtures.py"
    if ($LASTEXITCODE) { throw 'Fixture creation failed' }
    dotnet $compiler /nologo /out:Interop.exe @refs "/r:$managed/netstandard.dll" /r:0Harmony.dll "$PSScriptRoot/Interop.cs"
    if ($LASTEXITCODE) { throw 'Interop compilation failed' }
    python "$PSScriptRoot/mono.py" $game
    if ($LASTEXITCODE) { throw 'Interop checks failed' }
} finally {
    Pop-Location
}
