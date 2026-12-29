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
cl.exe /nologo /std:c++20 /LD /O2 /EHsc /MD /W3 /permissive- /D_CRT_SECURE_NO_WARNINGS /DFRAMEWARP_GTX src\latewarp.cpp gtx\backend.cpp gtx\NativeTest.cpp /Fo:build\ /Fe:build\GtxNativeTest.dll /link /NOLOGO /IMPLIB:build\GtxNativeTest.lib d3d12.lib d3dcompiler.lib dxgi.lib dxguid.lib || exit /b 1
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /unsafe /optimize /platform:x64 /define:WARP_AB,NATIVE_GTX /out:build\GtxNativeTest.exe gtx\GpuTest.cs gtx\PipelineTest.cs gtx\TurnTest.cs || exit /b 1
build\GtxNativeTest.exe gtx\warp.h
exit /b %errorlevel%

:toolset
set "vsdir="
for /f "usebackq delims=" %%i in (`"%vswhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vsdir=%%i"
if not defined vsdir exit /b 1
call "%vsdir%\VC\Auxiliary\Build\vcvars64.bat"
exit /b %errorlevel%
