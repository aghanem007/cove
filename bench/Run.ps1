[CmdletBinding()]
param(
    [ValidateSet('Offline','Development','Holdout')]
    [string]$Suite = 'Offline',
    [switch]$AllowWeb
)
$ErrorActionPreference = 'Stop'
if ($Suite -ne 'Offline' -and !$AllowWeb) {
    throw 'Live suites send public test queries and privacy probes to search providers. Add -AllowWeb to proceed.'
}
$project = Join-Path $PSScriptRoot '..\src\Cove.csproj'
dotnet restore $project --locked-mode
if ($LASTEXITCODE) { throw 'Restore failed' }
dotnet build $project -c Checks -p:Harness=true --no-restore
if ($LASTEXITCODE) { throw 'Build failed' }

$folder = Join-Path $env:LOCALAPPDATA "Cove\Runs\$Suite-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $folder | Out-Null
Write-Host "Run directory $folder"
$exe = Join-Path $PSScriptRoot '..\src\bin\Checks\net10.0-windows\Cove.Checks.exe'
if ($Suite -eq 'Offline') {
    $log = Join-Path $folder 'checks.txt'
    & $exe --offline-test $folder | Out-Null
} else {
    $file = if ($Suite -eq 'Holdout') { 'holdout.json' } else { 'questions.json' }
    Copy-Item (Join-Path $PSScriptRoot $file) (Join-Path $folder 'questions.json')
    $log = Join-Path $folder 'status.txt'
    & $exe --study --allow-web $folder | Out-Null
}
if (!(Test-Path $log)) { throw 'No results. Check for another active run.' }
Get-Content $log
if ((Get-Content $log -Tail 1) -ne 'Done') { throw 'Checks failed or were interrupted' }
