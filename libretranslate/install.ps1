# Installs LibreTranslate for this Windows account only, in one folder, with its own Python. MagTrad starts this from its "Install" button.
# Run again with other languages to add those. To remove everything, close MagTrad and delete the folder.
#   install.ps1 -From ja,zh,zt,ko -To en
# -From: the languages in the images, and -To: the language to translate to, as LibreTranslate calls them.
param([string]$Folder = "$env:LOCALAPPDATA\MagTradLibreTranslate", [string]$From = 'ja,zh,zt,ko', [string]$To = 'en', [switch]$Quiet)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # the progress bar makes downloads many times slower
$uvVersion = '0.14.0'
$uvHash = '4599e5fcab7f4eb1c1524c2ead0a95f825971b5d32015cdc22477193b4b7e27f'
$libre = '1.11.0'
$newest = '2027-01-01T00:00:00Z' # packages from after this date are not used, so that it installs the same way each time

function Invoke-Tool([string]$file, [string[]]$arguments) {
    # Programs write progress as errors, which must not stop the script.
    $ErrorActionPreference = 'Continue'
    & $file @arguments 2>&1 | ForEach-Object { Write-Host "  $_" }
    if ($LASTEXITCODE -ne 0) { throw "$(Split-Path $file -Leaf) stopped with error $LASTEXITCODE." }
}

$code = 1
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $Folder = (Resolve-Path $Folder).Path
    $uv = "$Folder\uv.exe"; $python = "$Folder\env\Scripts\python.exe"

    # Nothing outside the folder is used or changed.
    $env:UV_PYTHON_INSTALL_DIR = "$Folder\python"; $env:UV_CACHE_DIR = "$Folder\cache"; $env:UV_PYTHON_PREFERENCE = 'only-managed'; $env:UV_NO_CONFIG = '1'
    $env:UV_PYTHON_INSTALL_BIN = '0'; $env:UV_PYTHON_INSTALL_REGISTRY = '0'; $env:UV_LINK_MODE = 'copy'
    $env:PYTHONPATH = $null; $env:PYTHONHOME = $null; $env:PYTHONUTF8 = '1'; $env:PYTHONUNBUFFERED = '1'

    if (-not (Test-Path "$Folder\installed.txt") -or (Get-Content "$Folder\installed.txt" -TotalCount 1) -ne $libre) {
        # A server that is running ends when this list is gone.
        if (Test-Path "$Folder\languages.txt") { Remove-Item "$Folder\languages.txt"; Start-Sleep 4 }

        Write-Host '1. Downloading uv, which sets up Python (15 MB)'
        $zip = "$Folder\uv.zip"
        Invoke-WebRequest "https://github.com/astral-sh/uv/releases/download/$uvVersion/uv-x86_64-pc-windows-msvc.zip" -OutFile $zip -UseBasicParsing
        if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $uvHash) { Remove-Item $zip; throw 'The download of uv is damaged or was changed. Nothing was installed.' }
        Expand-Archive $zip $Folder -Force
        Remove-Item $zip

        Write-Host '2. Installing Python and LibreTranslate (about 160 MB)'
        Invoke-Tool $uv @('venv', '--clear', '--python', '3.12', "$Folder\env")
        Invoke-Tool $uv @('pip', 'install', '--python', $python, '--only-binary', ':all:', '--no-binary', 'langdetect,pysrt,flask-swagger,expiringdict,lexilang', '--exclude-newer', $newest, "libretranslate==$libre")
        if (Test-Path "$Folder\cache") { Remove-Item "$Folder\cache" -Recurse -Force }
        Set-Content "$Folder\installed.txt" $libre -Encoding ASCII
    }

    Write-Host '3. Downloading the languages (60 to 120 MB each)'
    Copy-Item "$PSScriptRoot\serve.py", "$PSScriptRoot\models.py" $Folder -Force
    Invoke-Tool $python @('-I', "$Folder\models.py", $From, $To)

    Write-Host ''
    Write-Host 'Finished. MagTrad starts LibreTranslate by itself when it is needed.'
    $code = 0
}
catch {
    Write-Host ''
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
    Write-Host 'Check the internet connection and try again. What was downloaded already is kept.'
    if (-not $Quiet) { Read-Host 'Press Enter to close' | Out-Null }
}
exit $code
