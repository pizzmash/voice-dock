$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type 'using System; using System.Runtime.InteropServices; public class ProbeWindow { [DllImport("user32")] public static extern bool ShowWindow(IntPtr h,int c); [DllImport("user32")] public static extern bool IsIconic(IntPtr h); [DllImport("user32")] public static extern IntPtr GetForegroundWindow(); }'
function Find-Slider($h) {
 $root=[Windows.Automation.AutomationElement]::FromHandle($h)
 $cond=New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty,[Windows.Automation.ControlType]::Slider)
 $root.FindAll([Windows.Automation.TreeScope]::Descendants,$cond)
}
$windows=@(Get-Process Discord -ErrorAction SilentlyContinue | Where-Object {$_.MainWindowHandle -ne 0})
"Discord windows: $($windows.Count)"
foreach($w in $windows){
 $s=@(Find-Slider $w.MainWindowHandle)
 "Discord exposed sliders: $($s.Count)"
}
# Test only our own WPF slider. Title acknowledges the application-side value change.
$fixture = @"
Add-Type -AssemblyName PresentationFramework
`$w=New-Object Windows.Window
`$w.Title='VoiceDockFixture100'
`$w.Width=260
`$w.Height=70
`$w.ShowActivated=`$false
`$s=New-Object Windows.Controls.Slider
`$s.Maximum=200
`$s.Value=100
`$s.Add_ValueChanged({`$w.Title='VoiceDockFixture'+`$s.Value})
`$w.Content=`$s
[void]`$w.ShowDialog()
"@
$encoded=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($fixture))
$p=Start-Process powershell.exe -WindowStyle Hidden -PassThru -ArgumentList @('-NoProfile','-STA','-EncodedCommand',$encoded)
try {
 for($i=0;$i -lt 50;$i++){Start-Sleep -Milliseconds 100;$p.Refresh();if($p.MainWindowTitle -eq 'VoiceDockFixture100'){break}}
 if($p.MainWindowTitle -ne 'VoiceDockFixture100'){throw 'Test window unavailable'}
 $h=$p.MainWindowHandle
 foreach($step in @(@(4,80),@(6,60))){
   [void][ProbeWindow]::ShowWindow($h,$step[0])
   Start-Sleep -Milliseconds 200
   $fg=[ProbeWindow]::GetForegroundWindow()
   $s=@(Find-Slider $h)
   if($s.Count -eq 1){
     $r=$s[0].GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern)
     $r.SetValue($step[1])
   }
   Start-Sleep -Milliseconds 200
   $p.Refresh()
   [pscustomobject]@{Target='WPF fixture';Minimized=[ProbeWindow]::IsIconic($h);Background=($fg -ne $h);FocusUnchanged=($fg -eq [ProbeWindow]::GetForegroundWindow());Sliders=$s.Count;ApplicationReceived=($p.MainWindowTitle -eq ('VoiceDockFixture'+$step[1]))} | ConvertTo-Json -Compress
 }
} finally {if(!$p.HasExited){$p.Kill()}}
