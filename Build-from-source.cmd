@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "ORBIT_CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%ORBIT_CSC%" goto noCompiler
set "ORBIT_OUT=%LOCALAPPDATA%\OrbitBuilds\build-%RANDOM%-%RANDOM%"
if exist "%ORBIT_OUT%" goto failed
mkdir "%ORBIT_OUT%"
if errorlevel 1 goto failed
pushd "%~dp0"
if errorlevel 1 goto failed
set "ORBIT_FLAGS=/nologo /langversion:5 /codepage:65001 /platform:x64 /optimize+ /warnaserror+ /reference:System.dll /reference:System.Core.dll /reference:System.Management.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Security.dll /reference:System.Xml.dll"
set "ORBIT_VAULT=Contracts.cs Core.cs WindowsHost.cs"
set "ORBIT_APP=Profiles.cs Board.cs Windows.cs Desktop.cs ProjectLog.cs ThreadDialog.cs Checkpoints.cs Resume.cs Studio.cs UsageReader.cs Limits.cs CodexBridge.cs LoginPanel.cs Tray.cs ProjectChat.cs %ORBIT_VAULT%"
echo Checking login recovery with synthetic data...
"%ORBIT_CSC%" %ORBIT_FLAGS% /target:exe /define:TEST_BUILD /main:CodexSwitcher.Tests /out:"%ORBIT_OUT%\VaultTests.exe" Tests.cs %ORBIT_VAULT%
if errorlevel 1 goto failedPop
"%ORBIT_OUT%\VaultTests.exe" --windows-crypto-test --windows-native-tests
if errorlevel 1 goto failedPop
echo Checking Orbit with temporary files and sample chat...
"%ORBIT_CSC%" %ORBIT_FLAGS% /target:exe /main:Orbit.Checks /out:"%ORBIT_OUT%\Checks.exe" Checks.cs MoreChecks.cs %ORBIT_APP%
if errorlevel 1 goto failedPop
"%ORBIT_OUT%\Checks.exe"
if errorlevel 1 goto failedPop
echo Building Orbit...
"%ORBIT_CSC%" %ORBIT_FLAGS% /target:winexe /main:Orbit.Program /win32icon:Orbit.ico /out:"%ORBIT_OUT%\Orbit.exe" %ORBIT_APP%
if errorlevel 1 goto failedPop
popd
echo Built "%ORBIT_OUT%\Orbit.exe"
if /i "%~1"=="--test-only" exit /b 0
start "" "%ORBIT_OUT%\Orbit.exe"
pause
exit /b 0
:failedPop
popd
:failed
echo Build or test failed. Nothing was launched.
if /i not "%~1"=="--test-only" pause
exit /b 1
:noCompiler
echo This build requires 64-bit Windows and .NET Framework 4.8.
if /i not "%~1"=="--test-only" pause
exit /b 1
