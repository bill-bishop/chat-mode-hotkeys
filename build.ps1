# Builds dist\ChatModeHotkeys.exe with the C# compiler that ships with Windows. -Test also runs the tests.
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$refs = 'System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll',
    'System.Net.Http.dll', 'System.Web.dll', 'System.Web.Extensions.dll' | ForEach-Object { "/r:$_" }
$common = @('/nologo', '/codepage:65001', '/warnaserror', '/optimize', "/win32manifest:$root\src\app.manifest") + $refs
New-Item -ItemType Directory -Force "$root\dist" | Out-Null

& $csc $common /target:winexe "/out:$root\dist\ChatModeHotkeys.exe" "$root\src\*.cs"
if ($LASTEXITCODE) { exit $LASTEXITCODE }
if ($Test) {
    & $csc $common /target:exe /main:ChatModeHotkeys.Tests "/out:$root\dist\Tests.exe" "$root\src\*.cs" "$root\test\*.cs"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
    & "$root\dist\Tests.exe"
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
}
Write-Output "Built $root\dist\ChatModeHotkeys.exe"
