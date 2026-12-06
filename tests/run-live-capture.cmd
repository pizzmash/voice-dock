@echo off
setlocal
pushd "%~dp0.." || exit /b 1
set "CAPTURE_TEST=dist\VoiceDock.CaptureTests.exe"
if not exist dist mkdir dist
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /codepage:65001 /platform:x64 /r:System.Management.dll "/out:%CAPTURE_TEST%" app\LiveCapture.cs app\LiveCaptureCom.cs app\LiveCaptureTarget.cs app\MixCaptureContract.cs tests\TestAudioOutput.cs tests\LiveCaptureTests.cs || goto fail
if /i "%~1"=="discovery" goto discovery
if /i "%~1"=="audio" goto audio
if not "%~1"=="" goto usage
"%CAPTURE_TEST%" || goto fail
goto done
:discovery
"%CAPTURE_TEST%" --discovery || goto fail
goto done
:audio
if "%~2"=="" goto shortaudio
"%CAPTURE_TEST%" --audio "%~2" || goto fail
goto done
:shortaudio
"%CAPTURE_TEST%" --audio || goto fail
goto done
:usage
echo Usage: run-live-capture.cmd [discovery ^| audio [seconds]]
:fail
popd
exit /b 1
:done
popd
exit /b 0

