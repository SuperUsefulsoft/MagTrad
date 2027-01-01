@echo off
rem Installs the text recognition that Windows needs to read languages in images.
rem Without anything behind its name: Japanese, Chinese and Korean. Otherwise the languages given, as in
rem   "Add languages.cmd" fr-FR ru-RU
setlocal
set "TAGS=%*"
if not defined TAGS set "TAGS=ja-JP zh-CN zh-TW ko-KR"
net session >nul 2>&1
if errorlevel 1 (
  echo Windows will now ask for administrator permission.
  powershell -NoProfile -Command "Start-Process -FilePath '%ComSpec%' -ArgumentList '/c \"\"%~f0\" %TAGS%\"' -Verb RunAs"
  exit /b
)
echo Installing text recognition from Windows Update for: %TAGS%
echo This can take several minutes.
echo.
for %%L in (%TAGS%) do (
  echo %%L
  powershell -NoProfile -Command "try { $c = Get-WindowsCapability -Online -ErrorAction Stop | Where-Object Name -like 'Language.OCR*%%L*'; if (-not $c) { throw 'not offered by this Windows version' }; if ($c.State -ne 'Installed') { $c | Add-WindowsCapability -Online -ErrorAction Stop | Out-Null }; '  installed' } catch { '  FAILED: ' + $_.Exception.Message }"
)
echo.
echo Finished. Close MagTrad if it is open, then start it again.
pause
