# Compila PluginsResolve.exe con el compilador de C# que trae Windows (.NET Framework 4).
param([string]$Salida = "$PSScriptRoot\PluginsResolve.exe")
if (-not (Test-Path "$PSScriptRoot\icono.ico")) { & "$PSScriptRoot\crear-icono.ps1" }
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ "/out:$Salida" "/win32icon:$PSScriptRoot\icono.ico" /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll "$PSScriptRoot\PluginsResolve.cs"
exit $LASTEXITCODE
