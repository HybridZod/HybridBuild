@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo ERROR: .NET Framework 4.x csc.exe not found at %CSC%
    pause
    exit /b 1
)
echo Building HybridBuild-Launcher.exe...
"%CSC%" /nologo /platform:x64 /target:winexe /optimize+ /out:launcher\new.exe /win32icon:launcher\assets\gta6.ico "/resource:launcher\assets\bg.png,bg.png" "/resource:launcher\assets\logo.png,logo.png" /r:System.Windows.Forms.dll /r:System.Drawing.dll launcher\Launcher.cs
if errorlevel 1 (
    echo Build failed!
    pause
    exit /b 1
)
move /y launcher\new.exe HybridBuild-Launcher.exe >nul
echo Done: HybridBuild-Launcher.exe
pause
