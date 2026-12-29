@echo off
setlocal
cd /d "%~dp0.."
if not exist build mkdir build
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /unsafe /optimize /platform:x64 /out:build\GtxGpuTest.exe gtx\GpuTest.cs gtx\PipelineTest.cs || exit /b 1
build\GtxGpuTest.exe gtx\warp.h
exit /b %errorlevel%
