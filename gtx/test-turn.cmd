@echo off
setlocal
cd /d "%~dp0.."
if not exist build mkdir build
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /unsafe /optimize /platform:x64 /define:WARP_AB /out:build\GtxTurnTest.exe gtx\GpuTest.cs gtx\PipelineTest.cs gtx\TurnTest.cs || exit /b 1
build\GtxTurnTest.exe gtx\warp.h
exit /b %errorlevel%
