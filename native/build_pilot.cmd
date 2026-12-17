@echo off
setlocal
cd /d "%~dp0.."
if not exist "build\universal" mkdir "build\universal"
if not exist "release" mkdir "release"
if not exist "research\universal-qa" mkdir "research\universal-qa"
if /i "%~1"=="ui" goto panel
if /I "%VSCMD_ARG_TGT_ARCH%"=="x64" goto compile
set "vswhere=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
set "vsroot="
if not exist "%vswhere%" goto missingVS
for /f "usebackq tokens=*" %%i in (`"%vswhere%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "vsroot=%%i"
if not defined vsroot goto missingVS
call "%vsroot%\Common7\Tools\VsDevCmd.bat" -arch=x64 -host_arch=x64 >nul
if errorlevel 1 exit /b 1
:compile
cd /d "%~dp0..\build\universal"
set common=/nologo /utf-8 /std:c++17 /O2 /MT /EHsc /W4 /DWF2_ROMU_MULTIVIEW /I..\..\vendor\minhook\include
set hooks=buffer.obj hook.obj trampoline.obj hde64.obj
cl /nologo /O2 /MT /c /I..\..\vendor\minhook\include ..\..\vendor\minhook\src\buffer.c ..\..\vendor\minhook\src\hook.c ..\..\vendor\minhook\src\trampoline.c ..\..\vendor\minhook\src\hde\hde64.c
if errorlevel 1 exit /b 1
cl %common% /DWF2_AUTO_TRIPLE /LD ..\..\native\romu_multiview.cpp %hooks% /link user32.lib /OUT:wf2-triple-v54-native.dll
if errorlevel 1 exit /b 1
cl %common% /DWF2_AUTO_TRIPLE /DWF2_NATIVE_WINDOW /DWF2_NATIVE_RESIZE /DWF2_DLL_NAME=L\"wf2-triple-v54-native.dll\" ..\..\native\controller.cpp /Fe:wf2-triple-v54-native-control.exe
if errorlevel 1 exit /b 1
cl %common% /DWF2_AUTO_TRIPLE ..\..\native\romu_multiview_test.cpp %hooks% /Fe:test-auto.exe /link user32.lib
if errorlevel 1 exit /b 1
test-auto.exe || exit /b 1
cl %common% /DWF2_AUTO_TRIPLE ..\..\native\monitor_span_test.cpp /Fe:test-monitors.exe /link user32.lib
if errorlevel 1 exit /b 1
test-monitors.exe || exit /b 1
cl %common% /DWF2_UHD ..\..\native\romu_multiview_test.cpp %hooks% /Fe:test-uhd.exe /link user32.lib
if errorlevel 1 exit /b 1
test-uhd.exe || exit /b 1
cl %common% ..\..\native\romu_multiview_test.cpp %hooks% /Fe:test-qhd.exe /link user32.lib
if errorlevel 1 exit /b 1
test-qhd.exe || exit /b 1
if not "%~2"=="" (
  if exist "%~dp2telemetry\TelemetryDataFormatPino.h" (
    cl %common% /I"%~dp2telemetry" ..\..\native\pino_layout_test.cpp /Fe:test-pino.exe
    if errorlevel 1 exit /b 1
    test-pino.exe || exit /b 1
  )
  cl %common% ..\..\native\romu_offsets_test.cpp /Fe:test-layout.exe
  if errorlevel 1 exit /b 1
  test-layout.exe "%~2" || exit /b 1
)
if /i "%~1"=="native" exit /b 0
:panel
cd /d "%~dp0.."
set fx=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319
set csc="%fx%\csc.exe" /nologo /platform:x64 /optimize+ /codepage:65001 /lib:"%fx%\WPF" /r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.Windows.Forms.dll,System.Drawing.dll,System.Web.Extensions.dll /resource:native\pilot\Hud.xaml,Hud.xaml /resource:native\pilot\Shell.xaml,Shell.xaml /resource:build\universal\wf2-triple-v54-native-control.exe,control /resource:build\universal\wf2-triple-v54-native.dll,engine /resource:vendor\minhook\LICENSE.txt,MinHook.txt /win32manifest:native\pilot\app.manifest /win32icon:native\pilot\Triple.ico
%csc% /target:winexe /out:build\universal\Wreckfest2-Triple.exe native\IRacingCameraImport.cs native\pilot\*.cs
if errorlevel 1 exit /b 1
%csc% /target:exe /define:QA /out:build\universal\TestPanel.exe native\IRacingCameraImport.cs native\pilot\*.cs
if errorlevel 1 exit /b 1
build\universal\TestPanel.exe
if errorlevel 1 exit /b 1
"%fx%\csc.exe" /nologo /target:exe /platform:x64 /optimize+ /codepage:65001 /lib:"%fx%\WPF" /r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll /out:build\universal\PortableSmoke.exe native\portable_smoke.cs
if errorlevel 1 exit /b 1
if "%~2"=="" (build\universal\PortableSmoke.exe) else (build\universal\PortableSmoke.exe "%~2")
if errorlevel 1 exit /b 1
if /i "%~3"=="stage" exit /b 0
copy /y "build\universal\Wreckfest2-Triple.exe" "release\Wreckfest2-Triple.exe" >nul
exit /b %errorlevel%

:missingVS
echo Install Visual Studio C++ Build Tools and a Windows SDK or use an x64 Developer Command Prompt. 1>&2
exit /b 1
