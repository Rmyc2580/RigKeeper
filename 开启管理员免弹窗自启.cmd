@echo off
chcp 65001 >nul
set "RK_EXE=%~dp0RigKeeper.exe"
if not exist "%RK_EXE%" set "RK_EXE=%~dp0dist\RigKeeper.exe"
if not exist "%RK_EXE%" (
    echo [错误] 未找到程序文件: "%RK_EXE%"
    pause
    exit /b 1
)
sc query PawnIO >nul 2>&1
if errorlevel 1 (
    set "PIO_EXE=%~dp0PawnIO_setup.exe"
    if not exist "%PIO_EXE%" set "PIO_EXE=%~dp0dist\PawnIO_setup.exe"
    if not exist "%PIO_EXE%" set "PIO_EXE=%~dp0tools\PawnIO_setup.exe"
    if exist "%PIO_EXE%" (
        echo [RigKeeper] 检测到当前电脑尚未安装 PawnIO 硬件直读驱动，正在调用内置安装包...
        start "" /wait "%PIO_EXE%" -install
    )
)
echo [RigKeeper] 正在请求一次性管理员授权，在当前电脑注册免弹窗自启计划任务...
"%RK_EXE%" --install-autostart
if errorlevel 1 (
    echo.
    echo [未完成] 管理员授权已取消或计划任务注册未完成（状态码 %errorlevel%）。
    pause
    exit /b %errorlevel%
)
echo.
echo [完成] 已在当前电脑注册 RigKeeper_AutoStart 最高权限自启计划任务！
echo 此后直接双击 RigKeeper.exe 或 [免弹窗启动RigKeeper.vbs] 均可免 UAC 弹窗打开。
pause
