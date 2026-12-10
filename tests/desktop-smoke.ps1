$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class TrayWindowCheck {
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    public static bool HasDockWindow(int processId) {
        IntPtr window = IntPtr.Zero;
        while ((window = FindWindowEx(IntPtr.Zero, window, null, "VoiceDock")) != IntPtr.Zero) {
            uint pid;
            GetWindowThreadProcessId(window, out pid);
            if (pid == processId) return true;
        }
        return false;
    }
}
'@
$guard=$null
if([Threading.Mutex]::TryOpenExisting('Local\VoiceDock.Desktop.Bridge',[ref]$guard)){$guard.Dispose();throw 'A developer bridge instance is already active.'}
$temp=Join-Path ([IO.Path]::GetTempPath()) ('voicedock-windowtest-'+[Guid]::NewGuid().ToString('N'))
New-Item -Type Directory -Path $temp | Out-Null
$exe=Join-Path $temp 'VoiceDock.exe'
Copy-Item -LiteralPath (Resolve-Path dist/VoiceDock.exe).ProviderPath -Destination $exe
$p=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList '--tray','--pcm-bridge','--lang=ja' -PassThru
function Search-Name($root,$name){
    $cond=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,$name)
    foreach($found in $root.FindAll([Windows.Automation.TreeScope]::Descendants,$cond)){if(!$found.Current.IsOffscreen){return $found}}
}
function Invoke-Name($root,$name){
    $e=Search-Name $root $name
    if(!$e){throw "Control missing: $name"}
    $inv=$null
    if($e.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$inv)){$inv.Invoke();return}
    throw "No InvokePattern: $name"
}
try {
    Start-Sleep -Milliseconds 1400
    if(!$p.WaitForInputIdle(6000)){throw 'Tray startup timed out'}
    # Include hidden windows so a Show followed by Hide fails this check.
    if([TrayWindowCheck]::HasDockWindow($p.Id)){throw 'Tray startup created the main window'}
    $other=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList '--pcm-bridge' -PassThru
    if(!$other.WaitForExit(6000)){throw 'Duplicate instance did not exit'}
    for($i=0;$i -lt 40;$i++){ $p.Refresh();if($p.MainWindowHandle -ne 0){break};Start-Sleep -Milliseconds 200 }
    if($p.MainWindowHandle -eq 0){throw 'Window not restored'}
    $root=[Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)
    Invoke-Name $root '設定'
    Start-Sleep -Milliseconds 250
    $demoButton=$root.FindFirst([Windows.Automation.TreeScope]::Descendants,(New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty,'デモで試す')))
    $demoButton.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Seconds 2
    foreach($name in @('Alpha','Bravo','Charlie')){if(!(Search-Name $root $name)){throw "Missing demo participant: $name"}}
    Invoke-Name $root 'OBS オーバーレイ'
    Start-Sleep -Milliseconds 200
    if(!(Search-Name $root 'ブラウザソース URL')){throw 'OBS panel missing'}
    Invoke-Name $root '設定'
    Start-Sleep -Milliseconds 200
    if(!(Search-Name $root '参加者の初期設定')){throw 'Participant defaults missing'}
    Invoke-Name $root 'ミキサー'
    Invoke-Name $root 'デモを終了'
    for($i=0;$i -lt 40;$i++){if((Search-Name $root '通話ミキサー') -and !(Search-Name $root 'デモを終了') -and !(Search-Name $root 'Charlie')){break};Start-Sleep -Milliseconds 150}
    if(!(Search-Name $root '通話ミキサー') -or (Search-Name $root 'デモを終了') -or (Search-Name $root 'Charlie')){throw 'Stale demo roster'}
    'PASS: release EXE, windowless tray startup, tray restore by relaunch, demo participants, OBS page, participant defaults, disconnect'
} finally { if(!$p.HasExited){$p.Kill();$p.WaitForExit()}; Remove-Item -LiteralPath $exe;[IO.Directory]::Delete($temp) }