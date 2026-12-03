# Builds PwaView.exe with the C# compiler that comes with Windows.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize /out:"$PSScriptRoot\PwaView.exe" /win32manifest:"$PSScriptRoot\app.manifest" /r:System.Windows.Forms.dll /r:System.Drawing.dll "$PSScriptRoot\PwaView.cs"
exit $LASTEXITCODE
