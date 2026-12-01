# Provision a dedicated Azure stack for CJM Apply (cjm-apply-rg).
# Creates: RG, ACR, Storage + file share, Static Web App.
# API runs as Azure Container Instances (subscription CAE / App Service quotas are exhausted).
#
# Usage: .\infra\provision.ps1

param(
    [string]$ResourceGroup = "cjm-apply-rg",
    [string]$Location = "eastus",
    [string]$StaticWebAppLocation = "eastus2",
    [string]$AcrName = "cjmapplyacr",
    [string]$StorageAccount = "cjmapplydata",
    [string]$FileShare = "apply-data",
    [string]$StaticWebAppName = "cjm-apply-web"
)

$ErrorActionPreference = "Stop"

function Invoke-Az {
    param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Args)
    & az @Args
    if ($LASTEXITCODE -ne 0) { throw "az $($Args -join ' ') failed with exit $LASTEXITCODE" }
}

Write-Host "=== CJM Apply Azure provision ==="
Write-Host "Subscription: $(az account show --query name -o tsv)"
Write-Host "Resource group: $ResourceGroup ($Location)"

Invoke-Az group create -n $ResourceGroup -l $Location -o none
Write-Host "RG ready."

Write-Host "Ensuring ACR $AcrName ..."
$prev = $ErrorActionPreference
$ErrorActionPreference = "Continue"
az acr show -n $AcrName -g $ResourceGroup -o none 2>$null
$acrExists = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $prev
if (-not $acrExists) {
    Invoke-Az acr create -n $AcrName -g $ResourceGroup -l $Location --sku Basic --admin-enabled true -o none
}
else {
    Invoke-Az acr update -n $AcrName -g $ResourceGroup --admin-enabled true -o none
}

Write-Host "Ensuring storage $StorageAccount + share $FileShare ..."
$ErrorActionPreference = "Continue"
az storage account show -n $StorageAccount -g $ResourceGroup -o none 2>$null
$saExists = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $prev
if (-not $saExists) {
    Invoke-Az storage account create `
        -n $StorageAccount `
        -g $ResourceGroup `
        -l $Location `
        --sku Standard_LRS `
        --kind StorageV2 `
        --allow-blob-public-access false `
        -o none
}
$storageKey = az storage account keys list -g $ResourceGroup -n $StorageAccount --query "[0].value" -o tsv
if (-not $storageKey) { throw "Could not read storage key" }
$ErrorActionPreference = "Continue"
az storage share show --account-name $StorageAccount --account-key $storageKey --name $FileShare -o none 2>$null
$shareExists = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $prev
if (-not $shareExists) {
    Invoke-Az storage share create --account-name $StorageAccount --account-key $storageKey --name $FileShare --quota 50 -o none
}

Write-Host "Ensuring Static Web App $StaticWebAppName ($StaticWebAppLocation) ..."
$ErrorActionPreference = "Continue"
az staticwebapp show -n $StaticWebAppName -g $ResourceGroup -o none 2>$null
$swaExists = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $prev
if (-not $swaExists) {
    Invoke-Az staticwebapp create `
        -n $StaticWebAppName `
        -g $ResourceGroup `
        -l $StaticWebAppLocation `
        --sku Free `
        -o none
}

Write-Host "Ensuring Container Instance provider ..."
Invoke-Az provider register -n Microsoft.ContainerInstance --wait -o none

$swaHost = az staticwebapp show -n $StaticWebAppName -g $ResourceGroup --query defaultHostname -o tsv
$swaToken = az staticwebapp secrets list -n $StaticWebAppName -g $ResourceGroup --query "properties.apiKey" -o tsv

Write-Host ""
Write-Host "=== Provision complete ==="
Write-Host "ResourceGroup:  $ResourceGroup"
Write-Host "ACR:            $AcrName.azurecr.io (admin enabled for ACI pulls)"
Write-Host "Storage:        $StorageAccount / $FileShare"
Write-Host "Static Web App: https://$swaHost"
Write-Host "API host:       Azure Container Instances via CjmApplyApi\deploy.ps1"
Write-Host ""
Write-Host "SWA_HOSTNAME=$swaHost"
Write-Host "SWA_DEPLOY_TOKEN=$swaToken"
Write-Host ""
Write-Host "Next: cd CjmApplyApi; .\deploy.ps1 -ApiKey `"your-secret`""
