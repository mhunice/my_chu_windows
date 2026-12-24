param(
    [string]$Version = '1.0.1',
    [string]$OutputDirectory,
    [string]$PrivateValuesFile
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'winui\dist' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$stage = Join-Path ([IO.Path]::GetTempPath()) ('MyCHU-release-' + [guid]::NewGuid().ToString('N'))
$appStage = Join-Path $stage 'MyCHU'
$setupStage = Join-Path $stage 'setup'
$auditScript = Join-Path $PSScriptRoot 'audit_windows_release.py'
$appProject = Join-Path $root 'winui\MyChu.WinUI\MyChu.WinUI.csproj'
$installerProject = Join-Path $root 'winui\installer\MyCHU.Setup\MyCHU.Setup.csproj'
$archive = Join-Path $OutputDirectory "MyCHU-portable-$Version-x64.zip"
$installer = Join-Path $OutputDirectory "MyCHU-Setup-$Version-x64.exe"
if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath $installer)) {
    throw 'Final output already exists. Select a new directory; do not silently replace a published release.'
}
if ($PrivateValuesFile) { $PrivateValuesFile = (Resolve-Path -LiteralPath $PrivateValuesFile).Path }
function Assert-Audit([string[]]$Inputs) {
    $auditArgs = @('-B', $auditScript) + $Inputs
    if ($PrivateValuesFile) { $auditArgs += @('--deny-values-file', $PrivateValuesFile) }
    & python @auditArgs
    if ($LASTEXITCODE -ne 0) { throw 'Privacy audit failed; publication is blocked.' }
}
New-Item -ItemType Directory -Path $stage, $OutputDirectory -Force | Out-Null
try {
    & dotnet publish $appProject -c Release -p:Platform=x64 -p:WindowsPackageType=None `
        -p:EnableMsixTooling=false -p:WindowsAppSDKSelfContained=true -p:SelfContained=true `
        -p:PublishTrimmed=false -p:DebugType=none -p:DebugSymbols=false -p:Version=$Version -o $appStage -nologo
    if ($LASTEXITCODE -ne 0) { throw 'Application publish failed.' }
    if (-not (Test-Path -LiteralPath (Join-Path $appStage 'MyChu.WinUI.pri'))) { throw 'WinUI resources are missing.' }
    Assert-Audit @('--directory', $appStage)
    Compress-Archive -LiteralPath $appStage -DestinationPath $archive -CompressionLevel Optimal
    Assert-Audit @('--archive', $archive)
    & dotnet publish $installerProject -c Release -p:Version=$Version -p:PayloadPath=$archive -o $setupStage -nologo
    if ($LASTEXITCODE -ne 0) { throw 'Installer publish failed.' }
    $builtInstaller = Join-Path $setupStage 'MyCHU.Setup.exe'
    Assert-Audit @('--installer', $builtInstaller, '--payload', $archive)
    Copy-Item -LiteralPath $builtInstaller -Destination $installer
    $hashLines = foreach ($file in @($installer, $archive)) {
        $hash = Get-FileHash -LiteralPath $file -Algorithm SHA256
        '{0}  {1}' -f $hash.Hash.ToLowerInvariant(), (Split-Path -Leaf $file)
    }
    Set-Content -LiteralPath (Join-Path $OutputDirectory 'SHA256SUMS.txt') -Value $hashLines -Encoding utf8
    Write-Output 'Release built; directory, ZIP and exact installer payload passed the privacy gate.'
    Write-Output $installer
    Write-Output $archive
}
finally {
    if ((Test-Path -LiteralPath $stage) -and (Split-Path -Leaf $stage).StartsWith('MyCHU-release-')) {
        # Only this invocation's generated staging tree, never an application profile.
        Add-Type -AssemblyName Microsoft.VisualBasic.Core
        [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory($stage,
            [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
            [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin)
    }
}
