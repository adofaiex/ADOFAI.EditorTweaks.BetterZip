param(
    [Parameter(Mandatory)] [string] $ModDirectory,
    [Parameter(Mandatory)] [string] $ManagedDirectory
)
$ErrorActionPreference = 'Stop'
$mod = (Resolve-Path -LiteralPath $ModDirectory).Path
$managed = (Resolve-Path -LiteralPath $ManagedDirectory).Path
$sdks = Join-Path (Split-Path (Get-Command dotnet).Source) "sdk"
$sdk = Get-ChildItem $sdks -Directory | Where-Object { $_.Name -match '^\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1
$compiler = Join-Path $sdk.FullName "Roslyn/bincore/csc.dll"
$framework = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319'
$refs = @('mscorlib', 'System', 'System.Core', 'System.Web.Extensions') | ForEach-Object { "/r:$framework/$_.dll" }
$refs += @("/r:$managed/netstandard.dll", '/r:SharpSevenZip.dll')
$files = (Get-ChildItem "$PSScriptRoot/../src/Features/ArchiveIo/*.cs" -Exclude ArchiveIoPatches.cs,ProgressOverlay.cs).FullName
$scratch = Join-Path ([IO.Path]::GetTempPath()) ("BetterZip-tests-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $scratch | Out-Null
Write-Host "Test files in $scratch"
Push-Location $scratch
try {
    Copy-Item "$mod/SharpSevenZip.dll", "$mod/System.*.dll", "$managed/UnityModManager/0Harmony.dll" .
    python "$PSScriptRoot/fixtures.py"
    if ($LASTEXITCODE) { throw "Fixture creation failed" }
    dotnet $compiler /nologo /out:Runner.exe @refs "$PSScriptRoot/Runner.cs"
    if ($LASTEXITCODE) { throw "Runner compilation failed" }
    .\Runner.exe $mod $managed
    if ($LASTEXITCODE) { throw "Extraction tests failed" }
    dotnet $compiler /nologo /out:Flows.exe /nullable:enable @refs /r:0Harmony.dll @files "$PSScriptRoot/Flows.cs"
    if ($LASTEXITCODE) { throw "Flow test compilation failed" }
    .\Flows.exe $mod
    if ($LASTEXITCODE) { throw "Flow tests failed" }
} finally {
    Pop-Location
}
