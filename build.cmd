@echo off
setlocal
pushd "%~dp0" || exit /b 1
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "FLAGS=/nologo /optimize+ /platform:x64 /codepage:65001 /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.Management.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Runtime.Serialization.dll /r:System.Net.Http.dll /lib:%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\WPF /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll"
set "RES=/resource:app\web\source.html,VoiceDock.source.html /resource:app\web\source.js,VoiceDock.source.js /resource:app\Theme.xaml,VoiceDock.Theme.xaml /resource:app\VoiceDock.ico,VoiceDock.ico"
if not exist dist mkdir dist
"%CSC%" %FLAGS% %RES% /target:winexe /win32icon:app\VoiceDock.ico /win32manifest:app\VoiceDock.manifest /out:dist\VoiceDock.exe app\*.cs || goto fail
if /i not "%~1"=="test" goto done
"%CSC%" %FLAGS% %RES% /target:exe /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /main:VoiceDock.ProductTests /out:dist\VoiceDock.Tests.exe app\*.cs tests\ProductTests.cs tests\DesignSmoke.cs tests\PortableMetadataStatus.cs tests\LiveRpcTests.cs tests\LiveLevelOwnershipTests.cs tests\LiveProductTests.cs || goto fail
dist\VoiceDock.Tests.exe || goto fail
:done
popd
exit /b 0
:fail
popd
exit /b 1
