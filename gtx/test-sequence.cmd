@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
if not exist build mkdir build
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /unsafe /optimize /platform:x64 /main:SequenceTest /out:build\SequenceTest.exe gtx\GpuTest.cs gtx\PipelineTest.cs gtx\VisualTest.cs gtx\SequenceTest.cs || exit /b 1
build\SequenceTest.exe %*
exit /b %errorlevel%
