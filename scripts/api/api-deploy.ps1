$ErrorActionPreference = "Stop"

$SCRIPTS_ROOT = Split-Path $PSScriptRoot -Parent

Import-Module (
    Join-Path $SCRIPTS_ROOT "common/DeployCommon.psm1"
) -Force

try {
    Start-Deployment `
        -Name "api" `
        -ConfigPath (Join-Path $PSScriptRoot ".env") `
        -LocalScript (Join-Path $PSScriptRoot "deploy.sh") `
        -AdditionalScripts @(
            (Join-Path $PSScriptRoot "service-setup.sh")
        ) `
        -SourceKey "LOCAL_PUBLISH" `
        -RemoteKey "REMOTE_PUBLISH" `
        -RequiredFile ".env" `
        -ScriptsRoot $SCRIPTS_ROOT
}
catch {
    exit 1
}