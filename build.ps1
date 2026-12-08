param(
    [string]$Blender = (Get-Command blender -ErrorAction SilentlyContinue).Source
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Blender) -or !(Test-Path -LiteralPath $Blender)) {
    throw 'Blender 5.3+ was not found. Add blender.exe to PATH or pass -Blender "C:\Path\To\blender.exe".'
}

Push-Location $PSScriptRoot
try {
    & $Blender --background --python (Join-Path $PSScriptRoot 'build_ex_pal.py')
    if ($LASTEXITCODE -ne 0) { throw 'Blender model generation failed.' }

    & $Blender --background (Join-Path $PSScriptRoot 'EX-PAL.blend') --python (Join-Path $PSScriptRoot 'export_desktop.py')
    if ($LASTEXITCODE -ne 0) { throw 'Desktop model export failed.' }

    & (Join-Path $PSScriptRoot 'build_desktop.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Desktop application build failed.' }
} finally {
    Pop-Location
}

Write-Host 'Build complete. Run .\start-pet.cmd to launch EX-PAL.'
