# Builds ClaudeSwitcher.exe with the C# compiler that comes with Windows.
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$src = "$PSScriptRoot\src"
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ "/out:$PSScriptRoot\ClaudeSwitcher.exe" "/win32icon:$src\ui\app.ico" `
    "/lib:$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll `
    /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:Microsoft.VisualBasic.dll /r:Microsoft.CSharp.dll `
    "/res:$src\ui\Theme.xaml,Theme.xaml" "/res:$src\ui\Main.xaml,Main.xaml" "/res:$src\ui\Overlay.xaml,Overlay.xaml" `
    "/res:$src\ui\Dialog.xaml,Dialog.xaml" "/res:$src\ui\Toast.xaml,Toast.xaml" "/res:$src\ui\app.ico,app.ico" `
    "$src\Core.cs" "$src\Hotkey.cs" "$src\App.cs" "$src\Ui.cs"
exit $LASTEXITCODE
