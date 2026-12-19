@echo off
setlocal

set "MOD_FILE=%~dp0OriaAI.tmod"
if not exist "%MOD_FILE%" (
    echo ERROR: OriaAI.tmod is not next to this installer.
    echo Extract the GitHub Actions artifact ZIP first, then run this file.
    pause
    exit /b 1
)

set "MOD_DIR=%USERPROFILE%\Documents\My Games\Terraria\tModLoader\Mods"
if exist "%MOD_DIR%" goto install

if defined OneDrive (
    if exist "%OneDrive%\Documents\My Games\Terraria\tModLoader\Mods" (
        set "MOD_DIR=%OneDrive%\Documents\My Games\Terraria\tModLoader\Mods"
        goto install
    )
)

if defined OneDrive (
    if exist "%OneDrive%\Documents\My Games\Terraria\tModLoader" (
        set "MOD_DIR=%OneDrive%\Documents\My Games\Terraria\tModLoader\Mods"
    )
)

:install
if not exist "%MOD_DIR%" mkdir "%MOD_DIR%"
if errorlevel 1 (
    echo ERROR: Could not create tModLoader Mods folder:
    echo %MOD_DIR%
    pause
    exit /b 1
)

copy /Y "%MOD_FILE%" "%MOD_DIR%\OriaAI.tmod" >nul
if errorlevel 1 (
    echo ERROR: Could not install OriaAI.tmod.
    pause
    exit /b 1
)

echo.
echo OriaAI has been installed to:
echo %MOD_DIR%
echo.
echo Open tModLoader, enable OriaAI in Workshop -^> Manage Mods, then load a world.
echo Press O in-game to open the OriaAI manager.
echo.
pause
