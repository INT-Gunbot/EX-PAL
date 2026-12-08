# Compatibility entry point for shortcuts created by earlier EX-PAL versions.
$ErrorActionPreference = 'Stop'
Start-Process -FilePath (Join-Path $PSScriptRoot 'EX-PAL.exe') -WindowStyle Hidden