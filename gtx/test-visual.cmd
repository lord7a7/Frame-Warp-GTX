@echo off
setlocal
cd /d "%~dp0.."
if not exist build mkdir build
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /unsafe /optimize /platform:x64 /main:VisualTest /out:build\VisualTest.exe gtx\GpuTest.cs gtx\PipelineTest.cs gtx\VisualTest.cs || exit /b 1
build\VisualTest.exe
exit /b %errorlevel%
