param(
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'

$yaml = Get-Content "extension.yaml" -Raw
if ($yaml -match 'Version:\s*([^\r\n]+)') {
    $version = $Matches[1].Trim()
} else {
    throw "Could not read Version from extension.yaml"
}

Write-Host "Building AutoGameFinder v$version (Release)..."
$buildArgs = @("build", "AutoGameFinder.csproj", "-c", "Release")
if ($NoRestore) {
    $buildArgs += "--no-restore"
}
& dotnet @buildArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

$stage = "dist\stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path "$stage\Localization", "$stage\Resources" | Out-Null

Copy-Item "bin\Release\AutoGameFinder.dll" "$stage\" -Force
Copy-Item "extension.yaml" "$stage\" -Force
Copy-Item "Resources\*.png" "$stage\Resources\" -Force
Copy-Item "Localization\*.xaml" "$stage\Localization\" -Force

$pextPath = "dist\AutoGameFinder_$version.pext"
$zipPath = "dist\AutoGameFinder_$version.zip"
if (Test-Path $pextPath) { Remove-Item $pextPath -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Compress-Archive -Path "$stage\*" -DestinationPath $zipPath -Force
Move-Item $zipPath $pextPath -Force
Remove-Item $stage -Recurse -Force

$info = Get-Item $pextPath
Write-Host "Packaged: $($info.FullName) ($([Math]::Round($info.Length / 1KB, 1)) KB)"
