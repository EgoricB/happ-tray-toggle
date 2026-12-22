@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "FLAGS=/nologo /codepage:65001 /optimize+ /platform:x64 /reference:System.Drawing.dll /reference:System.Windows.Forms.dll"
set "OUT=%TEMP%\HappTray-Build-%RANDOM%-%RANDOM%"
mkdir "%OUT%" || exit /b 1
"%CSC%" %FLAGS% /target:exe /define:GENERATE "/out:%OUT%\IconGen.exe" Icons.cs || exit /b 1
pushd "%OUT%" || exit /b 1
IconGen.exe || exit /b 1
popd
"%CSC%" %FLAGS% /target:winexe /win32manifest:Widget.manifest /out:..\HappTray.exe "/win32icon:%OUT%\HappTray.ico" Happ.cs Icons.cs Widget.cs QuietSwitch.cs Startup.cs || exit /b 1
echo Build complete.
popd
endlocal
