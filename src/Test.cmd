@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "OUT=%TEMP%\HappTrayTest.%RANDOM%.%RANDOM%"
set "FLAGS=/nologo /platform:x64 /codepage:65001 /reference:System.Drawing.dll /reference:System.Windows.Forms.dll"
mkdir "%OUT%" || goto failed
mkdir "%OUT%\test client" || goto failed
"%CSC%" %FLAGS% /target:winexe /define:STUB "/out:%OUT%\test client\Happ.exe" Tests.cs || goto failed
"%CSC%" %FLAGS% /target:exe /main:Tests /define:TESTS "/out:%OUT%\Tests.exe" "/resource:%OUT%\test client\Happ.exe,fixture" Tests.cs Happ.cs Icons.cs Widget.cs QuietSwitch.cs Startup.cs || goto failed
"%OUT%\Tests.exe" || goto failed
popd
exit /b 0
:failed
popd
exit /b 1
