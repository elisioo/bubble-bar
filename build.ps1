# Rebuilds app\BubbleBar.exe from src\ and starts it. Needs only the .NET SDK; nothing is downloaded.
param([switch]$NoStart)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out  = Join-Path $root 'app'
$exe  = Join-Path $out 'BubbleBar.exe'
$new  = Join-Path $root 'obj\BubbleBar.exe'      # built here first, so a failed build never removes the working bar
New-Item -ItemType Directory -Force $out, (Split-Path $new) | Out-Null

if (Test-Path $exe) { Start-Process $exe '--quit' -Wait; Start-Sleep -Milliseconds 500 }

$csc = Get-ChildItem 'C:\Program Files\dotnet\sdk\*\Roslyn\bincore\csc.dll' | Sort-Object LastWriteTime | Select-Object -Last 1
if (-not $csc) { throw 'The .NET SDK was not found.' }

$fw   = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$refs = 'mscorlib','System','System.Core','System.Security','System.Xaml','System.Web.Extensions','System.Runtime','System.Threading.Tasks',
        'System.Runtime.InteropServices.WindowsRuntime','System.Drawing','System.Windows.Forms','Microsoft.CSharp' | ForEach-Object { "/r:$fw\$_.dll" }
$refs += 'WindowsBase','PresentationCore','PresentationFramework','UIAutomationClient','UIAutomationTypes' | ForEach-Object { "/r:$fw\WPF\$_.dll" }
$refs += 'Windows.Foundation','Windows.Media','Windows.Storage' | ForEach-Object { "/r:C:\Windows\System32\WinMetadata\$_.winmd" }

$src = Get-ChildItem (Join-Path $root 'src\*.cs') | ForEach-Object FullName
& dotnet exec $csc.FullName /nologo /noconfig /nostdlib /target:winexe /platform:x64 /optimize+ /langversion:latest /nowarn:1701,1702 `
    "/win32manifest:$root\src\app.manifest" "/resource:$root\src\verses.txt,verses.txt" "/out:$new" $refs $src
if ($LASTEXITCODE -ne 0) { throw 'Build failed. The previous version was left in place.' }
Move-Item $new $exe -Force
Write-Host "Built $exe"

# Opened through Explorer so the bar is an ordinary desktop program, not a child of this terminal.
if (-not $NoStart) { explorer.exe $exe }
