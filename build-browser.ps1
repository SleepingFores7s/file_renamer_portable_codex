param([string]$OutputPath = (Join-Path $PSScriptRoot 'dist\File Renamer Portable.exe'))

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$destination = [IO.Path]::GetFullPath($OutputPath)
$page = Join-Path $root 'src\browser\index.html'
$windowsInput = Join-Path $root 'src\browser\WindowsInput.cs'
$source = Join-Path $root 'src\browser\Launcher.cs'
New-Item -ItemType Directory -Force (Split-Path $destination) | Out-Null
& $compiler /nologo /target:winexe /optimize+ "/out:$destination" /reference:System.Web.Extensions.dll "/resource:$page,index.html" $source $windowsInput
if ($LASTEXITCODE -ne 0) { throw 'Launcher compilation failed.' }
