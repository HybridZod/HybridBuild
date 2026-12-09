@echo off
setlocal
cd /d "%~dp0"
where cl >nul 2>&1 && goto have_cl
set "VCVARS="
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" goto no_vswhere
setlocal EnableDelayedExpansion
for /f "usebackq delims=" %%I in (`""!VSWHERE!" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath"`) do if exist "%%I\VC\Auxiliary\Build\vcvars64.bat" set "VCVARS=%%I\VC\Auxiliary\Build\vcvars64.bat"
endlocal & set "VCVARS=%VCVARS%"
:no_vswhere
if not defined VCVARS (echo Visual Studio C++ Build Tools not found. & exit /b 1)
call "%VCVARS%" >nul
:have_cl

lib /nologo /machine:x64 /def:sdk\vicehook\ViceHook.def /out:ViceHook.lib >nul || exit /b 1
cl /nologo /std:c++17 /O2 /EHsc /MT /LD /utf-8 /D_CRT_SECURE_NO_WARNINGS /Isdk /Isdk\vicehook\inc hybridbuild_addon.cpp /Fe:HybridBuild.asi /link /NOLOGO ViceHook.lib user32.lib
if errorlevel 1 exit /b 1
del hybridbuild_addon.obj HybridBuild.exp HybridBuild.lib ViceHook.lib 2>nul
echo Built HybridBuild.asi
exit /b 0
