@echo off
setlocal
pushd "%~dp0" || exit /b 1

:: A source checkout can also contain an older downloaded Scribo.exe.
if exist "Scribo.csproj" (
    dotnet --list-sdks 2>nul | findstr /r /c:"^9\." /c:"^[1-9][0-9]\." >nul
    if not errorlevel 1 goto build
)

:: Release packages work without an SDK.
for %%F in (
    "Scribo.exe"
    "bin\Release\net9.0-windows\win-x64\publish\Scribo.exe"
    "bin\Release\net9.0-windows\Scribo.exe"
    "bin\Debug\net9.0-windows\Scribo.exe"
) do (
    if exist %%F (
        start "" %%F
        goto done
    )
)
echo No Scribo build found. Install the .NET 9 SDK or download the full package.
goto failed

:build
dotnet build "Scribo.csproj" --configuration Release --nologo || goto failed
start "" "bin\Release\net9.0-windows\Scribo.exe"

:done
popd
exit /b 0

:failed
popd
exit /b 1
