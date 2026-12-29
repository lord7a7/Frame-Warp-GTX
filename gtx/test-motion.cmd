@echo off
setlocal
cd /d "%~dp0.."
if not exist build mkdir build
if not defined VCToolsInstallDir (
    set "vswhere=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
    set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
    call :toolset
    if errorlevel 1 exit /b 1
)
set "python_exe=%~1"
if not defined python_exe set "python_exe=python"
"%python_exe%" tests\prepare.py || exit /b 1
cl.exe /nologo /std:c++20 /O2 /EHsc /MD /W3 /permissive- /D_CRT_SECURE_NO_WARNINGS /DFRAMEWARP_GTX /I deps\reshade\include /I deps\imgui /I src /I build tests\camera.cpp src\latewarp.cpp gtx\backend.cpp /Fo:build\ /Fe:build\GtxMotionTest.exe /link /NOLOGO d3d12.lib d3dcompiler.lib dxgi.lib dxguid.lib user32.lib advapi32.lib version.lib || exit /b 1
if /i "%~2"=="--gpu-motion" (
    build\GtxMotionTest.exe --gpu-motion
) else (
    build\GtxMotionTest.exe
)
exit /b %errorlevel%

:toolset
set "vsdir="
for /f "usebackq delims=" %%i in (`"%vswhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vsdir=%%i"
if not defined vsdir exit /b 1
call "%vsdir%\VC\Auxiliary\Build\vcvars64.bat"
exit /b %errorlevel%
