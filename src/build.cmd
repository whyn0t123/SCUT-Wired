@echo off
setlocal
pushd "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "OPTS=/nologo /warnaserror+ /optimize+ /platform:x64 /codepage:65001 /r:System.Web.Extensions.dll,System.IO.Compression.dll,System.Security.dll,Microsoft.CSharp.dll /win32icon:Wired.ico"
"%CSC%" %OPTS% /target:winexe /main:Wired.Program /out:..\Wired.exe *.cs
if errorlevel 1 goto fail
if /I "%~1"=="test" (
  "%CSC%" %OPTS% /define:CHECKS /target:exe /main:Wired.Checks /out:..\Check.exe *.cs
  if errorlevel 1 goto fail
  "..\Check.exe"
  if errorlevel 1 goto fail
)
popd
exit /b 0
:fail
popd
exit /b 1
