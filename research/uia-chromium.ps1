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
# Use a private Chromium profile and a synthetic HTML control.
$profile=Join-Path ([IO.Path]::GetTempPath()) ('voicedock-slider-'+[guid]::NewGuid())
$html='<title>VoiceDockFixture100</title><label>Fixture volume<input type=range min=0 max=200 value=100 oninput="document.title=''VoiceDockFixture''+this.value"></label>'
$url='data:text/html;base64,'+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($html))
$p=Start-Process "$env:ProgramFiles\Google\Chrome\Application\chrome.exe" -WindowStyle Hidden -PassThru -ArgumentList @(('--user-data-dir="'+$profile+'"'),'--no-first-run','--no-default-browser-check','--force-renderer-accessibility',('--app='+$url))
try {
 for($i=0;$i -lt 50;$i++){Start-Sleep -Milliseconds 100;$p.Refresh();if($p.MainWindowTitle -like 'VoiceDockFixture100*'){break}}
 if($p.MainWindowTitle -notlike 'VoiceDockFixture100*'){throw 'Test window unavailable'}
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
   [pscustomobject]@{Target='Chrome fixture';Minimized=[ProbeWindow]::IsIconic($h);Background=($fg -ne $h);FocusUnchanged=($fg -eq [ProbeWindow]::GetForegroundWindow());Sliders=$s.Count;ApplicationReceived=($p.MainWindowTitle -like ('VoiceDockFixture'+$step[1]+'*'))} | ConvertTo-Json -Compress
 }
} finally {if(!$p.HasExited){[void]$p.CloseMainWindow();if(!$p.WaitForExit(3000)){$p.Kill()}}
 $full=[IO.Path]::GetFullPath($profile)
 if([IO.Path]::GetDirectoryName($full).TrimEnd('\') -eq [IO.Path]::GetTempPath().TrimEnd('\') -and [IO.Path]::GetFileName($full) -match '^voicedock-slider-[0-9a-f-]{36}$' -and (Test-Path -LiteralPath $full)){Remove-Item -Force -Recurse -LiteralPath $full}
}
