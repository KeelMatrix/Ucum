[CmdletBinding()]
param(
    [switch]$PreBrand,
    [ValidateSet('10','11')][string[]]$HostMajor = @('10','11'),
    [string]$ReleaseTag
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:KEELMATRIX_NO_TELEMETRY = '1'
$env:PYTHONDONTWRITEBYTECODE = '1'
Set-Location (Join-Path $PSScriptRoot '..')
function Invoke-Checked([string]$File, [string[]]$Arguments) {
    & $File @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$File exited with code $LASTEXITCODE" }
}
$python = if (Get-Command python3 -ErrorAction SilentlyContinue) { 'python3' } else { 'python' }
if ($IsWindows) { $python = 'python' }
if ($PreBrand -and ($ReleaseTag -or (Test-Path -LiteralPath 'icon.png'))) {
    throw 'Pre-brand validation applies only before a package icon exists.'
}
$contract = @('build/package_contract.py')
if ($ReleaseTag) { $contract += @('--tag', $ReleaseTag) }
Invoke-Checked $python $contract
Invoke-Checked $python @('build/test_contract.py')
Invoke-Checked dotnet @('restore','KeelMatrix.Ucum.slnx','--locked-mode','--force',
    '--configfile','NuGet.Config','-p:NuGetAudit=true')
Invoke-Checked dotnet @('format','KeelMatrix.Ucum.slnx','--no-restore','--verify-no-changes')
Invoke-Checked dotnet @('build','KeelMatrix.Ucum.slnx','-c','Release','--no-restore')
foreach ($major in $HostMajor) {
    foreach ($asset in 'net8.0','netstandard2.0') {
        $roll = if ($major -eq '11') { 'LatestMajor' } else { 'LatestPatch' }
        Invoke-Checked dotnet @('test','tests/KeelMatrix.Ucum.Tests','-c','Release','--no-restore',
            "-p:TestAsset=$asset", '--environment',"DOTNET_ROLL_FORWARD=$roll",
            '--environment',"UCUM_EXPECT_HOST=$major", '--environment',"UCUM_EXPECT_ASSET=$asset",
            '--logger','console;verbosity=detailed')
    }
}
Invoke-Checked dotnet @('list','KeelMatrix.Ucum.slnx','package','--vulnerable','--include-transitive','--no-restore')
$mode = if ($PreBrand) { 'pre-brand' } else { 'packages' }
$output = "artifacts/$mode"
$pack = @('pack','src/KeelMatrix.Ucum','-c','Release','--no-restore','--no-build','-o',$output)
if ($PreBrand) { $pack += '-p:PackageIcon=' }
Invoke-Checked dotnet $pack
$inspect = $contract + @('--packages',$output)
if ($PreBrand) { $inspect += '--pre-brand' }
Invoke-Checked $python $inspect
Invoke-Checked $python @('build/consumer.py',$output)
