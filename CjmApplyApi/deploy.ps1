# Deploy CjmApplyApi to Azure Container Instances in cjm-apply-rg.
# (This subscription allows only one Container Apps Environment, already used elsewhere.)
# Requires Docker Desktop running unless -SkipBuild is set.
#
# Provision first: ..\infra\provision.ps1
# Usage: .\deploy.ps1 -ApiKey "your-secret"

param(
    [Parameter(Mandatory = $true)]
    [string]$ApiKey,
    [string]$ResourceGroup = "cjm-apply-rg",
    [string]$AppName = "cjm-apply-api",
    [string]$AcrName = "cjmapplyacr",
    [string]$StorageAccount = "cjmapplydata",
    [string]$FileShare = "apply-data",
    [string]$DnsLabel = "cjm-apply-api",
    [string]$Location = "eastus",
    [string]$DbMountPath = "/mnt/apply",
    [string]$DbFileName = "cjm-apply.db",
    [string]$ImageTag = $(Get-Date -Format "yyyyMMddHHmmss"),
    [string[]]$SpaOrigins = @(),
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$apiDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $apiDir
Set-Location $apiDir

$dbPath = "$DbMountPath/$DbFileName".Replace("//", "/")
$image = "$AcrName.azurecr.io/cjm-apply-api:$ImageTag"

if ($SpaOrigins.Count -eq 0) {
    $swaHost = az staticwebapp show -n cjm-apply-web -g $ResourceGroup --query defaultHostname -o tsv 2>$null
    if ($LASTEXITCODE -eq 0 -and $swaHost) {
        $SpaOrigins = @("https://$swaHost")
    }
}

$corsPairs = @()
$corsIndex = 0
foreach ($rawOrigin in $SpaOrigins) {
    $origin = $rawOrigin.Trim().TrimEnd('/')
    if (-not $origin) { continue }
    $corsPairs += "Cors__Origins__$corsIndex=$origin"
    $corsIndex++
}
if ($corsPairs.Count -eq 0) {
    Write-Warning "SpaOrigins is empty; browser CORS will remain denied until you set Cors__Origins__N."
}

if (-not $SkipBuild) {
    docker info | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "Docker daemon is not running. Start Docker Desktop and retry."
    }

    Write-Host "Building $image locally (context: repo root) ..."
    docker build -f (Join-Path $apiDir "Dockerfile") -t $image $repoRoot
    if ($LASTEXITCODE -ne 0) { throw "docker build failed" }

    Write-Host "Ensuring ACR admin + login ..."
    az acr update -n $AcrName -g $ResourceGroup --admin-enabled true -o none
    if ($LASTEXITCODE -ne 0) { throw "acr update failed" }
    az acr login -n $AcrName | Out-Null
    docker push $image
    if ($LASTEXITCODE -ne 0) { throw "docker push failed" }
}
else {
    Write-Host "Skipping build; using $image"
}

$acrUser = az acr credential show -n $AcrName --query username -o tsv
$acrPass = az acr credential show -n $AcrName --query "passwords[0].value" -o tsv
if (-not $acrUser -or -not $acrPass) { throw "Could not read ACR admin credentials" }

$storageKey = az storage account keys list -g $ResourceGroup -n $StorageAccount --query "[0].value" -o tsv
if (-not $storageKey) { throw "Could not read storage account key" }

$envVars = @(
    "ASPNETCORE_URLS=http://+:80",
    "CJM_APPLY_DB=$dbPath"
) + $corsPairs
$secureEnvVars = @("CJM_APPLY_API_KEY=$ApiKey")

$prev = $ErrorActionPreference
$ErrorActionPreference = "Continue"
az container show -g $ResourceGroup -n $AppName -o none 2>$null
$exists = ($LASTEXITCODE -eq 0)
$ErrorActionPreference = $prev
if ($exists) {
    Write-Host "Deleting existing container $AppName (ACI replace) ..."
    az container delete -g $ResourceGroup -n $AppName --yes -o none
    if ($LASTEXITCODE -ne 0) { throw "container delete failed" }
}

Write-Host "Creating Azure Container Instance $AppName ..."
az container create `
    -g $ResourceGroup `
    -n $AppName `
    --location $Location `
    --image $image `
    --registry-login-server "$AcrName.azurecr.io" `
    --registry-username $acrUser `
    --registry-password $acrPass `
    --cpu 1 `
    --memory 1.5 `
    --os-type Linux `
    --ports 80 `
    --protocol Tcp `
    --ip-address Public `
    --dns-name-label $DnsLabel `
    --restart-policy Always `
    --azure-file-volume-account-name $StorageAccount `
    --azure-file-volume-account-key $storageKey `
    --azure-file-volume-share-name $FileShare `
    --azure-file-volume-mount-path $DbMountPath `
    --environment-variables @envVars `
    --secure-environment-variables @secureEnvVars `
    -o none
if ($LASTEXITCODE -ne 0) { throw "container create failed" }

# DNS label / FQDN can lag a few seconds after create.
$fqdn = $null
for ($i = 0; $i -lt 12 -and -not $fqdn; $i++) {
    Start-Sleep -Seconds 2
    $fqdn = az container show -g $ResourceGroup -n $AppName --query "ipAddress.fqdn" -o tsv
}
$ip = az container show -g $ResourceGroup -n $AppName --query "ipAddress.ip" -o tsv
$state = az container show -g $ResourceGroup -n $AppName --query "instanceView.state" -o tsv
$hostBase = if ($fqdn) { "http://$fqdn" } else { "http://$ip" }

Write-Host ""
Write-Host "Deployed: $hostBase  (state: $state)"
Write-Host "Health:   $hostBase/api/health"
Write-Host "Parse:    POST $hostBase/api/parse"
Write-Host "Import:   POST $hostBase/api/jobs/import"
Write-Host "Jobs:     GET  $hostBase/api/jobs"
Write-Host "Delete:   DELETE $hostBase/api/jobs/{id} | /api/jobs/batch/{batchId}"
Write-Host "SQL:      POST $hostBase/api/sql"
Write-Host "Header:   X-Api-Key: <your key>"
if ($corsPairs.Count -gt 0) {
    Write-Host "CORS:     $($SpaOrigins -join ', ')"
}
Write-Host "DB:       $dbPath on Azure Files $StorageAccount/$FileShare"
Write-Host ""
Write-Host "Note: ACI serves HTTP on port 80. Add HTTPS (Front Door / custom cert) when quota allows."
