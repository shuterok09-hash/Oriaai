@echo off
setlocal

set "BASE=%USERPROFILE%\Documents\My Games\Terraria\tModLoader\ModSources"

if not exist "%BASE%" (
    if defined OneDrive (
        if exist "%OneDrive%\Documents\My Games\Terraria\tModLoader\ModSources" (
            set "BASE=%OneDrive%\Documents\My Games\Terraria\tModLoader\ModSources"
        )
    )
)

if not exist "%~dp0build.txt" (
    echo ERROR: build.txt was not found.
    echo Extract the OriaAI repository ZIP and run install.bat from its root folder.
    pause
    exit /b 1
)

if not exist "%BASE%" (
    echo ERROR: tModLoader ModSources folder was not found.
    echo Start tModLoader once, close it, then run this installer again.
    echo Expected location:
    echo %USERPROFILE%\Documents\My Games\Terraria\tModLoader\ModSources
    pause
    exit /b 1
)

set "DEST=%BASE%\OriaAI"
if not exist "%DEST%" mkdir "%DEST%"

robocopy "%~dp0" "%DEST%" /E /R:2 /W:1 /XD ".git" ".github" "docs" /XF "install.bat" "README.md" ".gitignore"

if errorlevel 8 (
    echo.
    echo ERROR: Some files could not be copied.
    pause
    exit /b 1
)

echo.
echo OriaAI source files were copied to:
echo %DEST%
echo.
echo Next:
echo 1. Open tModLoader.
echo 2. Choose Workshop -^> Develop Mods.
echo 3. Select OriaAI and press Build + Reload.
echo 4. Enable OriaAI, load a world, and type /oriaai spawn 3 in chat.
echo.
pause
