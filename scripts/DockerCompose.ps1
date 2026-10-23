[CmdletBinding()]
param(
    [string]$WslDistribution = 'Ubuntu',
    [Parameter(Mandatory, ValueFromRemainingArguments)]
    [string[]]$ComposeArguments
)

$ErrorActionPreference = 'Stop'
$projectDirectory = Split-Path -Parent $PSScriptRoot
if (Get-Command docker -ErrorAction SilentlyContinue) {
    & docker compose --project-directory $projectDirectory --file (Join-Path $projectDirectory 'compose.yaml') @ComposeArguments
}
elseif (Get-Command wsl -ErrorAction SilentlyContinue) {
    if ($projectDirectory -notmatch '^([A-Za-z]):\\') {
        throw 'O fallback para WSL requer um projeto em uma unidade local do Windows.'
    }
    $driveLetter = $projectDirectory.Substring(0, 1).ToLowerInvariant()
    $relativeDirectory = $projectDirectory.Substring(3).Replace('\', '/')
    $linuxDirectory = "/mnt/$driveLetter/$relativeDirectory"
    & wsl --distribution $WslDistribution --cd $linuxDirectory -- docker compose --file compose.yaml @ComposeArguments
}
else {
    throw 'Instale Docker com Compose ou disponibilize Docker e Compose no WSL.'
}
if ($LASTEXITCODE -ne 0) {
    throw "O comando Docker Compose falhou (código: $LASTEXITCODE)."
}
