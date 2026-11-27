@echo off
setlocal
pushd "%~dp0"
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; Add-Type -AssemblyName System.IO.Compression.FileSystem; $z=[IO.Compression.ZipFile]::OpenRead((Resolve-Path 'downloads\LanLink-1.2-Windows.zip')); try { foreach($name in @('BouncyCastle.Cryptography.dll','InTheHand.Net.Personal.dll')) { $e=$z.GetEntry('LanLink-1.2/'+$name); [IO.Compression.ZipFileExtensions]::ExtractToFile($e,(Join-Path $PWD $name),$true) } } finally { $z.Dispose() }"
if errorlevel 1 goto finish
call src\build.cmd
:finish
set "result=%errorlevel%"
popd
exit /b %result%
