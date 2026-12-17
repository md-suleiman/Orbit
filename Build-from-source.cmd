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
set "ORBIT_FLAGS=/nologo /langversion:5 /platform:x64 /optimize+ /reference:System.Core.dll /reference:System.Management.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll"
echo Compiling Orbit diagnostics with .NET Framework...
"%ORBIT_CSC%" %ORBIT_FLAGS% /target:exe /main:Orbit.Checks /out:"%ORBIT_OUT%\Checks.exe" Checks.cs Profiles.cs Board.cs Windows.cs Desktop.cs ProjectLog.cs ThreadDialog.cs Checkpoints.cs Resume.cs
if errorlevel 1 goto failedPop
"%ORBIT_OUT%\Checks.exe"
if errorlevel 1 goto failedPop
echo Compiling Orbit...
"%ORBIT_CSC%" %ORBIT_FLAGS% /target:winexe /win32icon:Orbit.ico /out:"%ORBIT_OUT%\Orbit.exe" Profiles.cs Board.cs Windows.cs Desktop.cs ProjectLog.cs ThreadDialog.cs Checkpoints.cs Resume.cs
if errorlevel 1 goto failedPop
popd
echo Your local build is "%ORBIT_OUT%\Orbit.exe"
start "" "%ORBIT_OUT%\Orbit.exe"
pause
exit /b 0
:noCompiler
echo The 64-bit .NET Framework C# compiler was not found.
goto failed
:failedPop
popd
:failed
echo Orbit was not launched. See the message above.
pause
exit /b 1
