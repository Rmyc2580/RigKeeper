@echo off
setlocal
set "ROOT=%~dp0"
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"

set "MODE=%~1"
if "%MODE%"=="" set "MODE=universal"

if /I "%MODE%"=="help" goto :usage
if /I "%MODE%"=="--help" goto :usage
if /I "%MODE%"=="-h" goto :usage
if "%MODE%"=="/?" goto :usage

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [RigKeeper] ERROR: .NET Framework 4.x x64 compiler not found at "%CSC%"
    exit /b 1
)

set "PIO_SRC=%ROOT%\tools\PawnIO_setup.exe"
if not exist "%PIO_SRC%" set "PIO_SRC=%ROOT%\PawnIO_setup.exe"

if /I "%MODE%"=="universal" goto :build_uni
if /I "%MODE%"=="--universal" goto :build_uni
if /I "%MODE%"=="dedicated" goto :build_ded
if /I "%MODE%"=="--dedicated" goto :build_ded
if /I "%MODE%"=="all" goto :build_all
if /I "%MODE%"=="--all" goto :build_all

echo [RigKeeper] Unknown build target: %MODE%
goto :usage

:build_uni
call :compile_uni
exit /b %errorlevel%

:build_ded
call :compile_ded
exit /b %errorlevel%

:build_all
call :compile_uni
if errorlevel 1 exit /b %errorlevel%
call :compile_ded
exit /b %errorlevel%

:compile_uni
set "DIST_UNI=%ROOT%\dist"
set "OUT_UNI=%DIST_UNI%\RigKeeper.exe"
if not exist "%DIST_UNI%" mkdir "%DIST_UNI%"
if exist "%ROOT%\src\Resources\Nvidia.bin" copy /Y "%ROOT%\src\Resources\Nvidia.bin" "%DIST_UNI%\Nvidia.bin" >nul
if exist "%ROOT%\src\Resources\LpcIO.bin" copy /Y "%ROOT%\src\Resources\LpcIO.bin" "%DIST_UNI%\LpcIO.bin" >nul
if exist "%ROOT%\src\Resources\AMDFamily17.bin" copy /Y "%ROOT%\src\Resources\AMDFamily17.bin" "%DIST_UNI%\AMDFamily17.bin" >nul
if exist "%ROOT%\src\Resources\IntelMSR.bin" copy /Y "%ROOT%\src\Resources\IntelMSR.bin" "%DIST_UNI%\IntelMSR.bin" >nul
if exist "%PIO_SRC%" copy /Y "%PIO_SRC%" "%DIST_UNI%\PawnIO_setup.exe" >nul
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /d:UNIVERSAL_EDITION "/out:%OUT_UNI%" "/win32icon:%ROOT%\src\Resources\RigKeeper.ico" "/win32manifest:%ROOT%\src\app.manifest" /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll "%ROOT%\src\*.cs" "%ROOT%\src\Collectors\*.cs" "%ROOT%\src\Diagnosis\*.cs" "%ROOT%\src\MsiControl\*.cs" "%ROOT%\src\UI\*.cs"
if errorlevel 1 exit /b %errorlevel%
echo [RigKeeper] Build OK (Universal Edition - Default): %OUT_UNI%
exit /b 0

:compile_ded
set "DIST_DED=%ROOT%\dist_dedicated"
set "OUT_DED=%DIST_DED%\RigKeeper.exe"
if not exist "%DIST_DED%" mkdir "%DIST_DED%"
if exist "%ROOT%\src\Resources\Nvidia.bin" copy /Y "%ROOT%\src\Resources\Nvidia.bin" "%DIST_DED%\Nvidia.bin" >nul
if exist "%ROOT%\src\Resources\LpcIO.bin" copy /Y "%ROOT%\src\Resources\LpcIO.bin" "%DIST_DED%\LpcIO.bin" >nul
if exist "%ROOT%\src\Resources\AMDFamily17.bin" copy /Y "%ROOT%\src\Resources\AMDFamily17.bin" "%DIST_DED%\AMDFamily17.bin" >nul
if exist "%PIO_SRC%" copy /Y "%PIO_SRC%" "%DIST_DED%\PawnIO_setup.exe" >nul
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ "/out:%OUT_DED%" "/win32icon:%ROOT%\src\Resources\RigKeeper.ico" "/win32manifest:%ROOT%\src\app.manifest" /r:System.dll /r:System.Core.dll /r:System.Xml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll "%ROOT%\src\*.cs" "%ROOT%\src\Collectors\*.cs" "%ROOT%\src\Diagnosis\*.cs" "%ROOT%\src\MsiControl\*.cs" "%ROOT%\src\UI\*.cs"
if errorlevel 1 exit /b %errorlevel%
echo [RigKeeper] Build OK (Dedicated Edition - Optional): %OUT_DED%
exit /b 0

:usage
echo Usage: %~nx0 [universal ^| dedicated ^| all]
echo   universal  Build Universal Edition to dist\RigKeeper.exe (default)
echo   dedicated  Build Dedicated Edition to dist_dedicated\RigKeeper.exe
echo   all        Build both Universal and Dedicated editions
exit /b 0
