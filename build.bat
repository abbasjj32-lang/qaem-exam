@echo off
dotnet restore QaemExam.sln || exit /b 1
dotnet build QaemExam.sln -c Release --no-restore
