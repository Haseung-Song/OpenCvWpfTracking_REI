@echo off
setlocal
set "TORUSS_CONFIGURATION=%~1"
if not defined TORUSS_CONFIGURATION set "TORUSS_CONFIGURATION=Release"
if /i not "%TORUSS_CONFIGURATION%"=="Debug" if /i not "%TORUSS_CONFIGURATION%"=="Release" (
    echo Usage: build.cmd Debug or build.cmd Release
    exit /b 2
)
set "TORUSS_VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%TORUSS_VSWHERE%" (
    echo Install Visual Studio desktop .NET development and .NET Framework 4.7.2 targeting pack.
    exit /b 3
)
set "TORUSS_MSBUILD="
for /f "usebackq delims=" %%P in (`"%TORUSS_VSWHERE%" -latest -products * -requires Microsoft.Component.MSBuild -find MSBuild\Current\Bin\amd64\MSBuild.exe`) do if not defined TORUSS_MSBUILD set "TORUSS_MSBUILD=%%P"
if not defined TORUSS_MSBUILD (
    echo 64-bit MSBuild was not found. Install Visual Studio 2022 desktop .NET development.
    exit /b 3
)
"%TORUSS_MSBUILD%" "%~dp0OpenCvWpfTracking.csproj" /t:Build /p:Configuration=%TORUSS_CONFIGURATION% /p:Platform=x64 /p:UseSharedCompilation=false /p:GenerateResourceMSBuildArchitecture=x64 /nodeReuse:false /m:1 /v:minimal /nologo
exit /b %ERRORLEVEL%
