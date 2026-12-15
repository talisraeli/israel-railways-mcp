#!/usr/bin/env pwsh
<#
.SYNOPSIS
One-time Azure setup for the deploy job in .github/workflows/ci.yml.

.DESCRIPTION
Creates the container app, lets GitHub Actions deploy it with OpenID Connect (no password stored in GitHub),
and sets the repository's AZURE_* secrets and variables. After this, every push to main deploys.

Everything lives in its own resource group, israel-railways-mcp-rg: a Basic container registry (the one part with a
fixed monthly price), a Container Apps environment, and the app itself (which scales to zero). It gets its own
GitHub Actions identity, israel-railways-mcp-github, so this repo can only deploy this app. Running it again skips
whatever already exists.

The same steps as scripts/azure-setup.sh, for PowerShell 7 on Windows, macOS or Linux.

.EXAMPLE
az login; gh auth login
./scripts/azure-setup.ps1

.EXAMPLE
./scripts/azure-setup.ps1 -ResourceGroup my-rg -App my-app
#>
#Requires -Version 7
[CmdletBinding()]
param(
    [string] $Repo = 'talisraeli/israel-railways-mcp',
    [string] $App = 'israel-railways-mcp',
    [string] $ResourceGroup = 'israel-railways-mcp-rg',
    [string] $Location = 'germanywestcentral',
    [string] $GhIdentity = 'israel-railways-mcp-github',
    [string] $Cpu = '0.25',
    [string] $Memory = '0.5Gi',
    # Found in the resource group, or created, when left empty.
    [string] $Acr = '',
    [string] $EnvironmentName = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Say([string] $Message) { Write-Host "`n==> $Message" -ForegroundColor Cyan }

# Runs a CLI command and fails on a non-zero exit code, which PowerShell doesn't do by itself for native commands.
function Invoke-Cli {
    $exe, $rest = $args
    $output = & $exe @rest
    if ($LASTEXITCODE -ne 0) { throw "'$exe $($rest -join ' ')' failed with exit code $LASTEXITCODE." }
    if ($null -ne $output) { ($output -join "`n").Trim() } else { '' }
}

foreach ($tool in 'az', 'gh') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "$tool isn't installed or isn't on PATH." }
}

Say "Resource group $ResourceGroup"
if ((Invoke-Cli az group exists -n $ResourceGroup) -ne 'true') {
    Invoke-Cli az group create -n $ResourceGroup -l $Location | Out-Null
}

Say 'Container registry'
if (-not $Acr) { $Acr = Invoke-Cli az acr list -g $ResourceGroup --query '[0].name' -o tsv }
if (-not $Acr) {
    # Registry names are global, so add a random number if someone else has the plain one.
    $Acr = 'israelrailwaysmcp'
    if ((Invoke-Cli az acr check-name -n $Acr --query nameAvailable -o tsv) -ne 'true') {
        $Acr = "israelrailwaysmcp$(Get-Random -Minimum 1000 -Maximum 10000)"
    }
}
& az acr show -n $Acr -g $ResourceGroup --query name -o tsv *> $null
if ($LASTEXITCODE -ne 0) {
    Invoke-Cli az acr create -n $Acr -g $ResourceGroup -l $Location --sku Basic | Out-Null
}

Say 'Container Apps environment'
if (-not $EnvironmentName) { $EnvironmentName = Invoke-Cli az containerapp env list -g $ResourceGroup --query '[0].name' -o tsv }
if (-not $EnvironmentName) { $EnvironmentName = 'israel-railways-mcp-env' }
& az containerapp env show -n $EnvironmentName -g $ResourceGroup --query name -o tsv *> $null
if ($LASTEXITCODE -ne 0) {
    Invoke-Cli az containerapp env create -n $EnvironmentName -g $ResourceGroup -l $Location | Out-Null
}
Write-Host "Registry: $Acr, environment: $EnvironmentName"

& az containerapp show -n $App -g $ResourceGroup --query name -o tsv *> $null
if ($LASTEXITCODE -eq 0) {
    Say "Container app $App already exists"
}
else {
    Say "Creating container app $App (the first image is built in the cloud from the Dockerfile)"
    Invoke-Cli az containerapp up -n $App -g $ResourceGroup -l $Location `
        --environment $EnvironmentName --registry-server "$Acr.azurecr.io" `
        --source . --ingress external --target-port 8080 | Out-Host
}

Say "Sizing $App to $Cpu CPU and $Memory memory"
Invoke-Cli az containerapp update -n $App -g $ResourceGroup --cpu $Cpu --memory $Memory | Out-Null

Say "Letting GitHub Actions deploy $Repo"
$appId = Invoke-Cli az ad app list --display-name $GhIdentity --query '[0].appId' -o tsv
if (-not $appId) { $appId = Invoke-Cli az ad app create --display-name $GhIdentity --query appId -o tsv }
$spId = Invoke-Cli az ad sp list --filter "appId eq '$appId'" --query '[0].id' -o tsv
if (-not $spId) { $spId = Invoke-Cli az ad sp create --id $appId --query id -o tsv }

# GitHub puts the owner's and repo's numeric ids in the token subject, so a recreated repo with the same name can't match.
$ownerId = Invoke-Cli gh api "repos/$Repo" --jq .owner.id
$repoId = Invoke-Cli gh api "repos/$Repo" --jq .id
$owner, $name = $Repo -split '/', 2
$credential = "github-$name-main"
$existing = Invoke-Cli az ad app federated-credential list --id $appId --query "[?name=='$credential'].name" -o tsv
if (-not $existing) {
    # Passed as a file, because Windows PowerShell and native commands disagree on quotes inside arguments.
    $file = New-TemporaryFile
    try {
        @{
            name      = $credential
            issuer    = 'https://token.actions.githubusercontent.com'
            subject   = "repo:$owner@$ownerId/$name@$($repoId):ref:refs/heads/main"
            audiences = @('api://AzureADTokenExchange')
        } | ConvertTo-Json | Set-Content -Path $file -Encoding utf8NoBOM
        Invoke-Cli az ad app federated-credential create --id $appId --parameters "@$file" | Out-Null
    }
    finally {
        Remove-Item $file -ErrorAction SilentlyContinue
    }
}

# Least access: push images to the registry, update this one app.
$acrId = Invoke-Cli az acr show -n $Acr --query id -o tsv
$appResourceId = Invoke-Cli az containerapp show -n $App -g $ResourceGroup --query id -o tsv
foreach ($grant in @(@('AcrPush', $acrId), @('Contributor', $appResourceId))) {
    $role, $scope = $grant
    $assigned = Invoke-Cli az role assignment list --assignee $spId --role $role --scope $scope --query '[0].id' -o tsv
    if (-not $assigned) {
        # Object id and type, so a just-created identity doesn't have to show up in a directory lookup first.
        Invoke-Cli az role assignment create --assignee-object-id $spId --assignee-principal-type ServicePrincipal `
            --role $role --scope $scope | Out-Null
    }
}

Say "Setting the repository's secrets and variables"
$tenantId = Invoke-Cli az account show --query tenantId -o tsv
$subscriptionId = Invoke-Cli az account show --query id -o tsv
Invoke-Cli gh secret set AZURE_CLIENT_ID -R $Repo -b $appId | Out-Host
Invoke-Cli gh secret set AZURE_TENANT_ID -R $Repo -b $tenantId | Out-Host
Invoke-Cli gh secret set AZURE_SUBSCRIPTION_ID -R $Repo -b $subscriptionId | Out-Host
Invoke-Cli gh variable set AZURE_CONTAINER_APP -R $Repo -b $App | Out-Host
Invoke-Cli gh variable set AZURE_RESOURCE_GROUP -R $Repo -b $ResourceGroup | Out-Host
Invoke-Cli gh variable set AZURE_ACR_NAME -R $Repo -b $Acr | Out-Host

$fqdn = Invoke-Cli az containerapp show -n $App -g $ResourceGroup --query properties.configuration.ingress.fqdn -o tsv
Say "Done. Health check: https://$fqdn/health  MCP endpoint: https://$fqdn/mcp"
Write-Host "The next push to main deploys through GitHub Actions. To deploy now: gh workflow run CI -R $Repo --ref main"
