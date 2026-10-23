[CmdletBinding()]
param(
    [ValidateSet('Start', 'Stop', 'Status', 'Validate')]
    [string]$Action = 'Start',

    [string]$WslDistribution = 'Ubuntu'
)

$ErrorActionPreference = 'Stop'
[string[]]$composeArguments = switch ($Action) {
    'Start' { @('up', '--detach', '--wait', '--wait-timeout', '90', 'postgres') }
    'Stop' { @('stop', 'postgres') }
    'Status' { @('ps', 'postgres') }
    'Validate' { @('config', '--quiet') }
}

& (Join-Path $PSScriptRoot 'DockerCompose.ps1') -WslDistribution $WslDistribution -ComposeArguments $composeArguments
