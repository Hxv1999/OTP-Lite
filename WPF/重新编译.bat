@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo ============================================
echo  OTP Lite WPF - 编译
echo ============================================
dotnet build "OTP Lite.csproj" -c Release -v m
if errorlevel 1 (
  echo.
  echo [失败] 编译出错，请检查上面的错误信息。
  pause
  exit /b 1
)
echo.
echo [成功] 输出：bin\Release\net48\OTP Lite.exe
echo.
pause
