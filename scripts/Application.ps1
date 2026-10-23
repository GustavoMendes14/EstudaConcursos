[CmdletBinding()]
param(
    [ValidateSet('Start', 'Stop', 'Status', 'Validate', 'Build', 'Migrate')]
    [string]$Action = 'Start',
    [string]$WslDistribution = 'Ubuntu'
)

$ErrorActionPreference = 'Stop'
[string[]]$composeArguments = switch ($Action) {
    'Start' { @('up', '--detach', '--build', '--wait', '--wait-timeout', '180') }
    # Parar a aplicação preserva o PostgreSQL compartilhado com outros projetos.
    'Stop' { @('stop', 'frontend', 'backend') }
    'Status' { @('ps') }
    'Validate' { @('config', '--quiet') }
    'Build' { @('build', 'backend', 'frontend') }
    'Migrate' { @('run', '--build', '--rm', '--no-deps', 'backend', '--migrate') }
}
& (Join-Path $PSScriptRoot 'DockerCompose.ps1') -WslDistribution $WslDistribution -ComposeArguments $composeArguments
