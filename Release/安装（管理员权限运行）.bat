@echo off
title MEPRegionMarker v1.1 Setup

:: Check admin via VBS (no PowerShell dependency)
>nul 2>&1 "%SYSTEMROOT%\system32\cacls.exe" "%SYSTEMROOT%\system32\config\system"
if %errorlevel%==0 goto :gotAdmin

echo Set UAC = CreateObject^("Shell.Application"^) > "%temp%\getadmin.vbs"
echo UAC.ShellExecute "%~f0", "", "", "runas", 1 >> "%temp%\getadmin.vbs"
"%temp%\getadmin.vbs"
del "%temp%\getadmin.vbs"
exit /b

:gotAdmin
set "ADDINS=%ProgramData%\Autodesk\Revit\Addins\2022"

if not exist "%ADDINS%" (
    echo [ERROR] Revit 2022 Addins folder not found
    echo Path: %ADDINS%
    pause
    exit /b 1
)

set "INSTALLED=0"
if exist "%ADDINS%\MEPRegionMarker.dll" set "INSTALLED=1"

:menu
cls
echo ================================================
echo   MEPRegionMarker v1.1
echo ================================================
if "%INSTALLED%"=="1" (
    echo   Status: INSTALLED
    echo.
    echo   1. Reinstall (overwrite)
    echo   2. Uninstall
) else (
    echo   Status: NOT INSTALLED
    echo.
    echo   1. Install
)
echo.
set /p choice="  Enter option (1 or 2): "

if "%choice%"=="1" goto install
if "%choice%"=="2" goto uninstall
echo Invalid option.
pause
exit /b

:install
echo.
echo Installing...
if exist "%ADDINS%\MEPRegionMarker.dll" del /q "%ADDINS%\MEPRegionMarker.dll"
if exist "%ADDINS%\MEPRegionMarker.addin" del /q "%ADDINS%\MEPRegionMarker.addin"
copy /y "%~dp0MEPRegionMarker.dll" "%ADDINS%\" >nul
if %errorlevel% neq 0 (
    echo [ERROR] Failed to copy DLL. Check if Revit is running.
    pause
    exit /b 1
)

> "%ADDINS%\MEPRegionMarker.addin" (
    echo ^<?xml version="1.0" encoding="utf-8"?^>
    echo ^<RevitAddIns^>
    echo   ^<AddIn Type="Command"^>
    echo     ^<Name^>MEPRegionMarker^</Name^>
    echo     ^<Assembly^>%ADDINS%\MEPRegionMarker.dll^</Assembly^>
    echo     ^<ClientId^>a8b9c1d2-e3f4-5678-9abc-def012345678^</ClientId^>
    echo     ^<FullClassName^>MEPRegionMarker.Command^</FullClassName^>
    echo     ^<Description^>Mark MEP elements inside FilledRegion^</Description^>
    echo     ^<VendorId^>Custom^</VendorId^>
    echo   ^</AddIn^>
    echo ^</RevitAddIns^>
)

echo Done. Restart Revit 2022.
pause
exit /b

:uninstall
echo.
echo Uninstalling...
if exist "%ADDINS%\MEPRegionMarker.dll" (
    del /q "%ADDINS%\MEPRegionMarker.dll"
    echo Removed MEPRegionMarker.dll
)
if exist "%ADDINS%\MEPRegionMarker.addin" (
    del /q "%ADDINS%\MEPRegionMarker.addin"
    echo Removed MEPRegionMarker.addin
)
echo Done. Restart Revit 2022.
pause
exit /b
