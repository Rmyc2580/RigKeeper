@echo off
chcp 65001 >nul
set "PIO_EXE=%~dp0PawnIO_setup.exe"
if not exist "%PIO_EXE%" set "PIO_EXE=%~dp0dist\PawnIO_setup.exe"
if not exist "%PIO_EXE%" set "PIO_EXE=%~dp0tools\PawnIO_setup.exe"
if not exist "%PIO_EXE%" (
    echo [错误] 未找到驱动安装包 PawnIO_setup.exe
    pause
    exit /b 1
)
echo [RigKeeper] 正在启动内置的微软签名硬件直读驱动安装包 PawnIO_setup.exe ...
echo 安装完成后打开 RigKeeper，即可直读 CPU 结温/功耗、GPU BAR0 热点及主板水泵/风扇/电压！
start "" /wait "%PIO_EXE%" -install
if errorlevel 1 (
    echo.
    echo [提示] 驱动安装已取消或未完成（状态码 %errorlevel%）。
    pause
    exit /b %errorlevel%
)
echo.
echo [完成] PawnIO 硬件直读驱动安装已完成！
pause
