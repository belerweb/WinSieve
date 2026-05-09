@echo off
chcp 65001 >nul
cd /d "%~dp0"
echo running > build.lock
(
  echo === dotnet --info ===
  dotnet --info
  echo.
  echo === dotnet restore ===
  dotnet restore
  echo.Restore exit: %errorlevel%
  echo.
  echo === dotnet build -c Debug ===
  dotnet build -c Debug --nologo
  echo.Build exit: %errorlevel%
) > build.log 2>&1
del build.lock
