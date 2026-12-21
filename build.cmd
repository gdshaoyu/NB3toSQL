@echo off
cd /d "%~dp0"
dotnet restore --locked-mode || exit /b 1
dotnet build -c Release --no-restore || exit /b 1
if not exist dist mkdir dist
copy /Y bin\Release\net472\NB3toSQL.exe dist\NB3toSQL.exe || exit /b 1
