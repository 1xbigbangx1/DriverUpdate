@echo off
setlocal EnableDelayedExpansion
chcp 437 >nul 2>&1

rem ===========================================================================
rem  Driver Update Tool - launcher inteligente
rem  Detecta o Windows, escolhe a edicao correta e abre o aplicativo.
rem
rem  Layout esperado:
rem     legacy\x86\DriverUpdate.exe   legacy\x64\DriverUpdate.exe
rem     modern\x86\DriverUpdate.exe   modern\x64\DriverUpdate.exe
rem
rem  Uso:
rem     Instalar-e-Executar.bat            detecta sozinho
rem     Instalar-e-Executar.bat legacy     forca CLR 2.0 (Windows 7 RTM)
rem     Instalar-e-Executar.bat modern     forca .NET Framework 4.8
rem ===========================================================================

set "ROOT=%~dp0"
set "FORCE=%~1"
set "BUILD="
set "BITS="
set "EDITION="
set "WHY="
set "NET48=0"

title Driver Update Tool

echo.
echo  Driver Update Tool
echo  ================================================================
echo.

rem ---------------------------------------------------------------- arquitetura
set "ARCH=%PROCESSOR_ARCHITECTURE%"
if defined PROCESSOR_ARCHITEW6432 set "ARCH=%PROCESSOR_ARCHITEW6432%"
if /i "%ARCH%"=="AMD64" set "BITS=x64"
if /i "%ARCH%"=="x86"   set "BITS=x86"
if /i "%ARCH%"=="ARM64" set "BITS=x64"
if not defined BITS set "BITS=x86"
echo   Arquitetura do sistema : %ARCH%  -^>  binario %BITS%

rem ------------------------------------------------------------ build do Windows
for /f "tokens=3" %%a in ('reg query "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion" /v CurrentBuildNumber 2^>nul ^| find "CurrentBuildNumber"') do set "BUILD=%%a"
if not defined BUILD set "BUILD=0"
echo   Build do Windows       : !BUILD!

rem --------------------------------------------------------- .NET Framework 4.8
rem  528040 = 4.8 (Win10 1903+)   528372 = 4.8 no Win7 SP1   528449 = 4.8 no Win11
set "RAW48=0"
for /f "tokens=3" %%a in ('reg query "HKLM\SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" /v Release 2^>nul ^| find "Release"') do set "RAW48=%%a"
rem O registro devolve o DWORD em hexadecimal (ex.: 0x8234d). set /a converte
rem para decimal; sem isso a comparacao GEQ abaixo nao e confiavel.
set /a NET48=RAW48 2^>nul
if !NET48! GEQ 528040 (
    echo   .NET Framework 4.8    : presente ^(Release !NET48!^)
) else (
    echo   .NET Framework 4.8    : ausente
)

rem ------------------------------------------------------------------- decisao
if /i "%FORCE%"=="legacy" goto pick_legacy
if /i "%FORCE%"=="net35"  goto pick_legacy
if /i "%FORCE%"=="modern" goto pick_modern
if /i "%FORCE%"=="net48"  goto pick_modern

if !BUILD! LSS 7601 (
    set "EDITION=legacy"
    set "WHY=Windows anterior ao SP1 nao possui TLS 1.2"
    goto resolved
)
if !NET48! LSS 528040 (
    set "EDITION=legacy"
    set "WHY=.NET Framework 4.8 nao esta instalado"
    goto resolved
)
set "EDITION=modern"
set "WHY=Windows com TLS 1.2 e .NET Framework 4.8"
goto resolved

:pick_legacy
set "EDITION=legacy"
set "WHY=forcado por argumento"
goto resolved

:pick_modern
set "EDITION=modern"
set "WHY=forcado por argumento"

:resolved
echo   Edicao escolhida      : !EDITION!  -^>  !WHY!
echo.

set "EXE=%ROOT%!EDITION!\%BITS%\DriverUpdate.exe"

if exist "!EXE!" goto launch

rem -------------------------------------------------------- plano B: outra edicao
echo   [!] Nao encontrado: !EXE!
if /i "!EDITION!"=="legacy" (
    if exist "%ROOT%modern\%BITS%\DriverUpdate.exe" set "EXE=%ROOT%modern\%BITS%\DriverUpdate.exe"
) else (
    if exist "%ROOT%legacy\%BITS%\DriverUpdate.exe" set "EXE=%ROOT%legacy\%BITS%\DriverUpdate.exe"
)
if exist "!EXE!" (
    echo   [i] Usando a outra edicao disponivel.
    goto launch
)

rem ---------------------------------------------------------- plano C: outra arch
if /i "%BITS%"=="x64" (
    if exist "%ROOT%!EDITION!\x86\DriverUpdate.exe" (
        set "EXE=%ROOT%!EDITION!\x86\DriverUpdate.exe"
        echo   [i] Binario x64 ausente; usando x86 ^(funciona em Windows x64^).
        goto launch
    )
) else (
    if exist "%ROOT%!EDITION!\x64\DriverUpdate.exe" (
        echo   [X] Este Windows e 32 bits e so existe o binario x64.
        goto notfound
    )
)

goto notfound

:launch
echo   Executando            : !EXE!
echo  ================================================================
echo   Aceite o prompt do UAC. A janela abrira em seguida.
echo.
start "" "!EXE!"
if errorlevel 1 goto failed
echo   Aplicativo iniciado com sucesso.
timeout /t 4 /nobreak >nul
exit /b 0

:notfound
echo.
echo   [ERRO] Nenhum executavel encontrado.
echo.
echo   Extraia TODO o conteudo do .zip para uma pasta antes de executar.
echo   Estrutura esperada:
echo.
echo       esta pasta\
echo         Instalar-e-Executar.bat
echo         LEIA-ME.txt
echo         legacy\x86\DriverUpdate.exe ...
echo         legacy\x64\DriverUpdate.exe ...
echo         modern\x86\DriverUpdate.exe ...
echo         modern\x64\DriverUpdate.exe ...
echo.
pause
exit /b 2

:failed
echo.
echo   [ERRO] Falha ao iniciar o aplicativo.
echo   O arquivo pode estar bloqueado pelo antivirus ou corrompido.
echo.
pause
exit /b 3