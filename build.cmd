@echo off
rem Builds dist\Aegis DNS.exe using the C# compiler that comes with Windows.
rem No Visual Studio or downloads needed.
setlocal
pushd "%~dp0"

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Could not find the .NET Framework C# compiler.
  popd & exit /b 1
)

if not exist dist mkdir dist
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ ^
  /win32icon:src\AegisDns\icon.ico ^
  /out:"dist\Aegis DNS.exe" ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  src\AegisDns\*.cs
set "ERR=%ERRORLEVEL%"

if "%ERR%"=="0" (echo Built dist\Aegis DNS.exe) else (echo Build failed.)
popd
exit /b %ERR%
