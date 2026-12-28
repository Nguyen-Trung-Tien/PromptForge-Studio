@echo off
chcp 65001 >nul
setlocal EnableDelayedExpansion

set "REPO_ROOT=%~dp0"
set "PROPS_FILE=%REPO_ROOT%Directory.Build.props"
set "TARGET_VER=%~1"
set "SKIP_PROMPT=0"

for %%A in (%*) do (
    if /I "%%~A"=="--skip-prompt" set "SKIP_PROMPT=1"
)

echo ============================================================
echo  PromptForge Studio - 1-Click Production Release Pipeline
echo ============================================================

if "%TARGET_VER%"=="" (
    for /f "tokens=3 delims=<>" %%V in ('findstr /i "<Version>" "%PROPS_FILE%"') do set "CUR_VER=%%V"
    for /f "tokens=1-3 delims=.-" %%A in ("!CUR_VER!") do (
        set /a "NEXT_PATCH=%%C+1"
        set /a "NEXT_MINOR=%%B+1"
        set "SUGGEST_PATCH=%%A.%%B.!NEXT_PATCH!"
        set "SUGGEST_MINOR=%%A.!NEXT_MINOR!.0"
    )
    echo Phien ban hien tai : !CUR_VER!
    echo Goi y tang Patch   : !SUGGEST_PATCH! ^(Mac dinh khi bam Enter^)
    echo Goi y tang Minor   : !SUGGEST_MINOR!
    set /p "TARGET_VER=Nhap phien ban SemVer moi [!SUGGEST_PATCH!]: "
    if "!TARGET_VER!"=="" set "TARGET_VER=!SUGGEST_PATCH!"
)

if "%TARGET_VER%"=="" (
    echo [LOI] Chua nhap phien ban phat hanh.
    pause
    exit /b 1
)

set "CL_VI="
set "CL_EN="
if "%SKIP_PROMPT%"=="0" (
    set /p "CL_VI=Ghi chu Changelog (vi, Enter de dung mac dinh): "
    set /p "CL_EN=Changelog summary (en, Enter for default): "
)

where pwsh >nul 2>nul
if %ERRORLEVEL%==0 (
    set "PS_EXE=pwsh"
) else (
    set "PS_EXE=powershell.exe"
)

echo.
echo [INFO] Dang chay scripts\release.ps1 bang %PS_EXE% cho v%TARGET_VER%...
if "%SKIP_PROMPT%"=="1" (
    "%PS_EXE%" -NoProfile -ExecutionPolicy Bypass -File "%REPO_ROOT%scripts\release.ps1" -Version "%TARGET_VER%" -ChangelogVi "%CL_VI%" -ChangelogEn "%CL_EN%" -SkipPrompt
) else (
    "%PS_EXE%" -NoProfile -ExecutionPolicy Bypass -File "%REPO_ROOT%scripts\release.ps1" -Version "%TARGET_VER%" -ChangelogVi "%CL_VI%" -ChangelogEn "%CL_EN%"
)
set "EXIT_CODE=%ERRORLEVEL%"

if not "%EXIT_CODE%"=="0" (
    echo.
    echo [THAT BAI] Quy trinh release dung tai buoc loi ^(ExitCode=%EXIT_CODE%^).
    if "%SKIP_PROMPT%"=="0" pause
    exit /b %EXIT_CODE%
)

echo.
echo [HOAN TAT] Da dong goi va kiem chung 100%% thanh cong cho v%TARGET_VER%!
if "%SKIP_PROMPT%"=="0" pause
exit /b 0
