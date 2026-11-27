@echo off
setlocal
pushd "%~dp0"
"%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /out:"..\LanLink.exe" /r:"..\BouncyCastle.Cryptography.dll" /r:"..\InTheHand.Net.Personal.dll" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll App.cs Link.cs DesktopClipboard.cs
set "buildresult=%errorlevel%"
popd
exit /b %buildresult%

