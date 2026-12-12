# Mouse Stabilizer - tremor and dyskinesia filter for mouse input on Windows
# Copyright (C) 2026 Manuel Tomasello
#
# This program is free software: you can redistribute it and/or modify
# it under the terms of the GNU General Public License as published by
# the Free Software Foundation, either version 3 of the License, or
# (at your option) any later version.
#
# This program is distributed in the hope that it will be useful,
# but WITHOUT ANY WARRANTY; without even the implied warranty of
# MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
# GNU General Public License for more details.
#
# You should have received a copy of the GNU General Public License
# along with this program.  If not, see <https://www.gnu.org/licenses/>.
#
# SPDX-License-Identifier: GPL-3.0-or-later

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
