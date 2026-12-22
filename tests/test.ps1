# Builds and runs the tests on throwaway profiles in the temp folder. Your own Claude has to be running: the tests
# check that they leave it alone. They press keys and move focus, so leave the PC alone for about a minute.
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$root = Split-Path $PSScriptRoot
$out = "$PSScriptRoot\out"
# Not under the repo: Claude writes no log when its profile is inside %APPDATA%\Claude, and a test reads that log.
$data = "$env:TEMP\claude-switcher-tests-$PID"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $out | Out-Null
$options = '/nologo', '/d:TRACE', '/platform:x64', "/lib:$fw\WPF"
$options += 'PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Xaml', 'System.Web.Extensions',
    'System.Windows.Forms', 'System.Drawing', 'Microsoft.VisualBasic', 'Microsoft.CSharp' | ForEach-Object { "/r:$_.dll" }
$options += Get-ChildItem "$root\src\ui" -File | ForEach-Object { "/res:$($_.FullName),$($_.Name)" }
$sources = (Get-ChildItem "$root\src\*.cs").FullName
$failed = 0
foreach ($test in 'UiTest', 'Flow') {
    & "$fw\csc.exe" $options "/main:$test" "/out:$out\$test.exe" $sources "$PSScriptRoot\$test.cs"
    if ($LASTEXITCODE -ne 0) { exit 1 }
    & "$out\$test.exe" "$data\$test" $out
    if ($LASTEXITCODE -ne 0) { $failed++ }
}
if (Test-Path $data) { Remove-Item $data -Recurse -Force }
exit $failed
