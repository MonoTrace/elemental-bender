$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (-not (Test-Path '.venv/Scripts/python.exe')) {
    & ./setup-python.ps1
}
& ./.venv/Scripts/python.exe -m pip install -r python/requirements-lstm.txt
if ($LASTEXITCODE -ne 0) { throw 'TensorFlow installation failed.' }
