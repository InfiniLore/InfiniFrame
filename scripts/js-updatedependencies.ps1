# Preview with ./scripts/js-updatedependencies.ps1 -WhatIf
# Add -IncludeMajor for breaking upgrades or -AuditFix to apply pnpm audit overrides.
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = 'High')]
param(
    [switch] $IncludeMajor,
    [switch] $AuditFix
)

$ErrorActionPreference = 'Stop'
$RepositoryRoot = Split-Path -Parent $PSScriptRoot

function Invoke-WorkspacePnpm {
    param([string[]] $Arguments)

    & pnpm --dir $RepositoryRoot @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "pnpm $($Arguments -join ' ') failed (exit code $LASTEXITCODE)."
    }
}

$UpdateArguments = @('--recursive', 'update')
if ($IncludeMajor) {
    # Angular and vue-tsc require TypeScript 6. Upgrade the compiler separately with those tools.
    $UpdateArguments += @('--latest', '!typescript')
}

if ($PSCmdlet.ShouldProcess($RepositoryRoot, "pnpm $($UpdateArguments -join ' ')")) {
    Invoke-WorkspacePnpm -Arguments $UpdateArguments
}

if ($AuditFix -and $PSCmdlet.ShouldProcess($RepositoryRoot, 'Apply pnpm audit overrides and refresh the lockfile')) {
    Invoke-WorkspacePnpm -Arguments @('audit', '--fix')
    Invoke-WorkspacePnpm -Arguments @('install', '--no-frozen-lockfile')
}
