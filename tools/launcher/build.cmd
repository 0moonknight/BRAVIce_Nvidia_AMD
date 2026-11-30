@echo off
setlocal

rem Builds the icons and both desktop launchers.
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "REFS=/r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll"

if not exist "%CSC%" (
    echo ERROR: .NET Framework C# compiler not found.
    pause
    exit /b 1
)

pushd "%~dp0"

rem Build the icon generator.
"%CSC%" /nologo /target:exe /optimize+ /r:System.Drawing.dll "/out:%TEMP%\MatportMakeIcon.exe" "MakeIcon.cs"
if errorlevel 1 goto :error

rem Generate both icons locally.
"%TEMP%\MatportMakeIcon.exe" "%~dp0matport.ico"
if errorlevel 1 goto :error

"%TEMP%\MatportMakeIcon.exe" "%~dp0matport-test.ico" test
if errorlevel 1 goto :error

rem Build the normal launcher.
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /nowarn:429 %REFS% "/win32icon:%~dp0matport.ico" "/out:%USERPROFILE%\Desktop\Matport VI.exe" "MatportLauncher.cs"
if errorlevel 1 goto :error

rem Build the test launcher.
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /nowarn:429 /define:TEST %REFS% "/win32icon:%~dp0matport-test.ico" "/out:%USERPROFILE%\Desktop\test_Matport_VI.exe" "MatportLauncher.cs"
if errorlevel 1 goto :error

rem Copy the normal launcher into the project root.
copy /y "%USERPROFILE%\Desktop\Matport VI.exe" "%~dp0..\..\Matport VI.exe" >nul
if errorlevel 1 goto :error

echo.
echo Build completed successfully.
popd
pause
exit /b 0

:error
echo.
echo BUILD FAILED.
popd
pause
exit /b 1