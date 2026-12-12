# Registry operations are restricted to the current user's two private verbs/CLSID registrations.
$script:Verbs = @(
    @{ Name='ShellDateEditor.Created'; Id='{F72AEF52-9C6C-4B26-907F-9D74E6D1E41B}'; Mode='created'; Caption='만든 날짜 수정' },
    @{ Name='ShellDateEditor.Modified'; Id='{0BD84239-1F75-4D55-88F1-99C492AE7B5B}'; Mode='modified'; Caption='수정된 날짜 수정' }
)
$script:VerbRoot = 'Software\Classes\AllFilesystemObjects\shell'
$script:ClsidRoot = 'Software\Classes\CLSID'
$script:AppIdRoot = 'Software\Classes\AppID'
function Get-RegistryViews {
    if ([Environment]::Is64BitOperatingSystem) { return @([Microsoft.Win32.RegistryView]::Registry64, [Microsoft.Win32.RegistryView]::Registry32) }
    return @([Microsoft.Win32.RegistryView]::Registry32)
}
function Open-UserRegistry([Microsoft.Win32.RegistryView]$View) {
    return [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::CurrentUser,$View)
}
function Register-DateClasses([string]$Exe) {
    foreach ($view in Get-RegistryViews) {
        $root = Open-UserRegistry $view
        try {
            foreach ($verb in $script:Verbs) {
                $clsid = $root.CreateSubKey("$script:ClsidRoot\$($verb.Id)")
                try {
                    $clsid.SetValue('', "ShellDateEditor $($verb.Mode)", [Microsoft.Win32.RegistryValueKind]::String)
                    # Use default launching-user identity. No separate AppID per CLSID in the shared EXE.
                    $clsid.DeleteValue('AppID',$false)
                    $server = $clsid.CreateSubKey('LocalServer32')
                    try {
                        $server.SetValue('', ('"{0}" --server' -f $Exe), [Microsoft.Win32.RegistryValueKind]::String)
                        $server.SetValue('ServerExecutable',$Exe,[Microsoft.Win32.RegistryValueKind]::String)
                    } finally { $server.Dispose() }
                } finally { $clsid.Dispose() }
            }
        } finally { $root.Dispose() }
    }
}
function Register-DateMenus {
    foreach ($view in Get-RegistryViews) {
        $root = Open-UserRegistry $view
        try {
            foreach ($verb in $script:Verbs) {
                $key = $root.CreateSubKey("$script:VerbRoot\$($verb.Name)")
                try {
                    $key.SetValue('', $verb.Caption, [Microsoft.Win32.RegistryValueKind]::String)
                    $key.SetValue('MUIVerb', $verb.Caption, [Microsoft.Win32.RegistryValueKind]::String)
                    $key.SetValue('MultiSelectModel','Player',[Microsoft.Win32.RegistryValueKind]::String)
                    $key.SetValue('NeverDefault','',[Microsoft.Win32.RegistryValueKind]::String)
                    $command = $key.CreateSubKey('command')
                    try { $command.SetValue('DelegateExecute',$verb.Id,[Microsoft.Win32.RegistryValueKind]::String) }
                    finally { $command.Dispose() }
                } finally { $key.Dispose() }
            }
        } finally { $root.Dispose() }
    }
}
function Remove-DateVerbs {
    foreach ($view in Get-RegistryViews) {
        $root = Open-UserRegistry $view
        try {
            foreach ($verb in $script:Verbs) {
                $root.DeleteSubKeyTree("$script:VerbRoot\$($verb.Name)",$false)
                $root.DeleteSubKeyTree("$script:ClsidRoot\$($verb.Id)",$false)
                $root.DeleteSubKeyTree("$script:AppIdRoot\$($verb.Id)",$false)
            }
        } finally { $root.Dispose() }
    }
}
function Notify-Explorer {
    if (-not ('ShellDateEditorSetup.Native' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace ShellDateEditorSetup {
    public static class Native {
        [DllImport("shell32.dll")] public static extern void SHChangeNotify(uint ev, uint flags, IntPtr a, IntPtr b);
    }
}
'@
    }
    [ShellDateEditorSetup.Native]::SHChangeNotify(0x08000000,0,[IntPtr]::Zero,[IntPtr]::Zero)
}
