@echo off
rem Runs the tests on the newest installed .NET runtime (e.g. .NET 11) instead of the targeted one,
rem to catch runtime behaviour changes such as the exact double-to-decimal conversion of .NET 11.
rem Extra arguments are passed to dotnet test, e.g. .\test-net11.bat --filter FullyQualifiedName~Sqlite
rem The test projects share the test databases, so they run one after another, not in parallel.
setlocal
set DOTNET_ROLL_FORWARD=LatestMajor
set RESULT=0
dotnet test Gehtsoft.EF.Test\Gehtsoft.EF.Test.csproj %*
if errorlevel 1 set RESULT=1
dotnet test Gehtsoft.EF.Db.SqlDb.Sql.Test\Gehtsoft.EF.Db.SqlDb.Sql.Test.csproj %*
if errorlevel 1 set RESULT=1
exit /b %RESULT%
