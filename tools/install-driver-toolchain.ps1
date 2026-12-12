param(
    [switch]$AcceptPackages
)

$ErrorActionPreference = 'Stop'

Write-Host 'Installing Visual Studio 2022 Build Tools...' -ForegroundColor Cyan
$arguments = '--wait --passive --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended'
winget install --id Microsoft.VisualStudio.2022.BuildTools --exact --source winget --override $arguments

Write-Host 'Installing Windows Driver Kit for Windows 11 26100...' -ForegroundColor Cyan
winget install --id Microsoft.WindowsWDK.10.0.26100 --exact --source winget

Write-Host 'Toolchain installation requested. Reboot if Windows requests it.' -ForegroundColor Green
