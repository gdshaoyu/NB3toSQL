@echo off
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /optimize+ /codepage:65001 /nowarn:0649 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll NB3toSQL.cs
