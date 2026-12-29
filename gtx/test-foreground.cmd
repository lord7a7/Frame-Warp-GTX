@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
if not exist build mkdir build
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /unsafe /optimize /platform:x64 /main:ForegroundTest /out:build\GtxForegroundTest.exe gtx\GpuTest.cs gtx\PipelineTest.cs gtx\VisualTest.cs gtx\ForegroundTest.cs || exit /b 1
build\GtxForegroundTest.exe
exit /b %errorlevel%
