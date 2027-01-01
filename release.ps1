# Builds MagTrad and packs it for a GitHub release: build\release\MagTrad-<version>.zip
# GitHub runs this by itself when a tag such as v4.12.0 is pushed: see .github\workflows\release.yml
param([string]$Tag, [string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$build = Join-Path $here 'build\release'

$versions = 'source\ImageTranslate.csproj', 'source\browser\BrowserHost.csproj' | ForEach-Object { ([xml](Get-Content (Join-Path $here $_) -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } }
$version = @($versions)[0]
if (@($versions | Select-Object -Unique).Count -ne 1) { throw "The two .csproj files have different versions: $versions" }
if ($Tag -and $Tag -ne "v$version") { throw "The tag is $Tag, but the version in the .csproj files is $version" }

if (Test-Path $build) { Remove-Item $build -Recurse -Force }
$pack = Join-Path $build 'MagTrad'
New-Item -ItemType Directory -Force $pack | Out-Null

# One after the other, as they share the obj folder.
foreach ($one in @('source\ImageTranslate.csproj', 'app'), @('source\browser\BrowserHost.csproj', 'host')) {
    & $Dotnet build (Join-Path $here $one[0]) -c Release -o (Join-Path $build $one[1]) -v q
    if ($LASTEXITCODE -ne 0) { throw "$($one[0]) could not be built" }
}
Copy-Item "$build\app\*" $pack -Recurse -Exclude '*.pdb', '*.xml', '*.lib'
Copy-Item "$build\host\BrowserHost.exe", "$build\host\BrowserHost.exe.config" $pack

# The build leaves DirectML out.
$packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$directMl = Get-ChildItem (Join-Path $packages 'microsoft.ai.directml\*\bin\x64-win\DirectML.dll') | Sort-Object { [version]$_.Directory.Parent.Parent.Name } | Select-Object -Last 1
if (-not $directMl) { throw 'DirectML.dll was not found among the NuGet packages' }
Copy-Item $directMl.FullName $pack

foreach ($name in 'browser add-on', 'fonts', 'licences', 'libretranslate') { Copy-Item (Join-Path $here $name) $pack -Recurse -Force }
foreach ($name in 'README.txt', 'Add languages.cmd', 'OFL-ComicNeue.txt') { Copy-Item (Join-Path $here $name) $pack }

$zip = Join-Path $build "MagTrad-$version.zip"
& "$env:SystemRoot\System32\tar.exe" -a -c -f $zip -C $build MagTrad
if ($LASTEXITCODE -ne 0) { throw 'The zip file could not be made' }
Write-Output $zip
