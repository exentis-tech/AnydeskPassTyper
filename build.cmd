@echo off
REM ==========================================================================
REM  AnyDesk PassTyper - build script
REM  Developed by Marwen Mahmoud - https://github.com/exentis-tech/AnydeskPassTyper
REM
REM  1) Builds out\AnyDeskPassTyper.exe with the C# compiler built into Windows
REM     (.NET Framework 4.x - nothing to install)
REM  2) Builds out\AnyDeskPassTyper.msi if WiX is installed
REM       install once:  winget install Microsoft.DotNet.SDK.8
REM                      dotnet tool install --global wix --version 5.0.2
REM  3) Optional code signing: set SIGN_THUMBPRINT=<cert thumbprint> first
REM ==========================================================================
setlocal
cd /d "%~dp0"
set "VERSION=2.0.0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [ERROR] .NET Framework 4.x compiler not found.
  exit /b 1
)
if not exist out mkdir out

echo [1/3] Compiling AnyDeskPassTyper.exe %VERSION% ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ ^
  /out:out\AnyDeskPassTyper.exe ^
  /win32icon:assets\app.ico /win32manifest:src\app.manifest ^
  /resource:assets\app.ico,PassTyper.app.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.Security.dll /r:System.Runtime.Serialization.dll ^
  src\AnyDeskPassTyper.cs
if errorlevel 1 (
  echo [ERROR] Compilation failed.
  exit /b 1
)
echo       OK: out\AnyDeskPassTyper.exe

if defined SIGN_THUMBPRINT (
  echo [2/3] Signing exe ...
  signtool sign /sha1 %SIGN_THUMBPRINT% /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 out\AnyDeskPassTyper.exe
  if errorlevel 1 exit /b 1
) else (
  echo [2/3] Signing skipped ^(set SIGN_THUMBPRINT to sign^)
)

where wix >nul 2>nul
if errorlevel 1 (
  echo [3/3] WiX not found - MSI skipped. Install: dotnet tool install --global wix --version 5.0.2
  exit /b 0
)
echo [3/3] Building MSI ...
wix build -arch x64 -d Version=%VERSION% -b out -b assets -o out\AnyDeskPassTyper.msi installer\AnyDeskPassTyper.wxs
if errorlevel 1 (
  echo [ERROR] MSI build failed.
  exit /b 1
)
if defined SIGN_THUMBPRINT signtool sign /sha1 %SIGN_THUMBPRINT% /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 out\AnyDeskPassTyper.msi
echo       OK: out\AnyDeskPassTyper.msi
echo Done.
