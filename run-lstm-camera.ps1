$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot/python"
& ../.venv/Scripts/python.exe -u realtime_combat.py --udp @args
