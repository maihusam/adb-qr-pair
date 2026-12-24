# Builds AdbQrPair.exe with the C# compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /warn:4 `
    "/out:$PSScriptRoot\AdbQrPair.exe" `
    "/win32manifest:$PSScriptRoot\src\app.manifest" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "$PSScriptRoot\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw "Build failed." }
"Built $PSScriptRoot\AdbQrPair.exe"
