# Copyright (C) 2026 Loveless Gaming
# SPDX-License-Identifier: GPL-3.0-or-later
# Builds Loveless Damage Meter, runs the core and Kiln.TestKit tests, and zips the mod in Kiln's folder layout:
#   dist\loveless-damage-meter-<version>.zip  ->  loveless-damage-meter\{kiln.mod.json, LovelessDamageMeter.dll, .pdb, mod-icon.png, README.md, LICENSE}
# Import it with:  kilnctl library import dist\loveless-damage-meter-<version>.zip
# Optional: -KilnHost <game>\kiln\host (default: found in the usual Steam folders)
#           -KilnFeed <folder with Kiln's .nupkg release assets> (copied into .kiln-packages for the Kiln.TestKit tests)
#           -SkipTests
param(
    [string]$KilnHost = "",
    [string]$KilnFeed = "",
    [switch]$SkipTests
)
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
if (-not $KilnHost) {
    $KilnHost = @(
        "${env:ProgramFiles(x86)}\Steam\steamapps\common\Enshrouded\kiln\host",
        "C:\Steam\steamapps\common\Enshrouded\kiln\host",
        "D:\SteamLibrary\steamapps\common\Enshrouded\kiln\host"
    ) | Where-Object { Test-Path (Join-Path $_ "Kiln.Api.dll") } | Select-Object -First 1
    if (-not $KilnHost) { throw "Kiln not found: pass -KilnHost <Enshrouded>\kiln\host" }
}
if ($KilnFeed) {
    $pk = Join-Path $root ".kiln-packages"
    New-Item -ItemType Directory -Force $pk | Out-Null
    Copy-Item (Join-Path $KilnFeed "Kiln.*.nupkg") $pk -Force
}
$manifest = Get-Content (Join-Path $root "kiln.mod.json") -Raw | ConvertFrom-Json
$id = $manifest.id
$version = $manifest.version

dotnet build (Join-Path $root "LovelessDamageMeter.csproj") -c Release -nologo -v q "-p:KilnHost=$KilnHost" "-p:Version=$version"
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$out = Join-Path $root "bin\Release\net10.0"
$dll = Join-Path $out "LovelessDamageMeter.dll"
$built = (Get-FileHash $dll -Algorithm SHA256).Hash
if (-not $SkipTests) {
    # The tests run against the Release build, with the same properties, so the DLL they load is the one that gets zipped.
    foreach ($proj in "LovelessDamageMeter.Tests", "LovelessDamageMeter.KilnTests") {
        dotnet test (Join-Path $root "tests\$proj\$proj.csproj") -c Release -nologo -v q "-p:KilnHost=$KilnHost" "-p:Version=$version"
        if ($LASTEXITCODE -ne 0) { throw "tests failed: $proj" }
    }
    $tested = Join-Path $root "tests\LovelessDamageMeter.KilnTests\bin\Release\net10.0\LovelessDamageMeter.dll"
    if ((Get-FileHash $dll -Algorithm SHA256).Hash -ne $built) { throw "the test run rebuilt $dll differently: not packing" }
    if ((Get-FileHash $tested -Algorithm SHA256).Hash -ne $built) { throw "the Kiln tests loaded a different DLL than the one to be zipped: not packing" }
}

$dist = Join-Path $root "dist"
$stage = Join-Path $dist $id
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }   # dist\ is build output, rebuilt each pack
New-Item -ItemType Directory -Force $stage | Out-Null
# No .pdb in the zip: it would hold the paths of the PC it was built on.
foreach ($f in "kiln.mod.json", "LovelessDamageMeter.dll", "mod-icon.png") {
    Copy-Item (Join-Path $out $f) $stage
}
# Player README: everything before the build notes.
$readme = Get-Content (Join-Path $root "README.md") -Raw
# The banner, buttons and footer are for the GitHub page only: the zip gets a plain title.
$readme = $readme -replace '(?s)^<h1.*?</h1>\s*<p align="center">.*?</p>\s*', "# Loveless Damage Meter`n`n"
$readme = $readme -replace '(?s)\s*The banner art was made in Google Gemini\.\s*<p align="center">.*?</p>\s*$', "`n"
$cut = $readme.IndexOf("## Building")
if ($cut -gt 0) { $about = $readme.IndexOf("## About"); $readme = $readme.Substring(0, $cut) + $(if ($about -gt $cut) { $readme.Substring($about) } else { "" }) }
Set-Content (Join-Path $stage "README.md") $readme -Encoding utf8 -NoNewline
Copy-Item (Join-Path $root "LICENSE") $stage

$zip = Join-Path $dist "$id-$version.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $zip -Leaf)" | Set-Content "$zip.sha256" -Encoding ascii
Write-Host "packed $zip ($hash)"
