<#
  Deploys FactoryPulse to the current kubectl context.
  Reads DOCKERHUB_USER, TAG and MSSQL_SA_PASSWORD from .env, creates the secret,
  fills the image names into the manifests and applies them.

  Prerequisite: ingress-nginx installed in the cluster, e.g.
    kubectl apply -f https://raw.githubusercontent.com/kubernetes/ingress-nginx/controller-v1.11.3/deploy/static/provider/cloud/deploy.yaml
#>
param(
    [string]$EnvFile = (Join-Path $PSScriptRoot ".env")
)

$ErrorActionPreference = "Stop"

if (-not (Test-Path $EnvFile)) {
    throw "Missing $EnvFile. Copy .env.example to .env and fill it in."
}

$settings = @{}
Get-Content $EnvFile | Where-Object { $_ -match '^\s*([A-Z_]+)\s*=\s*(.*)\s*$' } | ForEach-Object {
    $settings[$Matches[1]] = $Matches[2]
}

foreach ($key in "DOCKERHUB_USER", "TAG", "MSSQL_SA_PASSWORD", "RABBITMQ_USER", "RABBITMQ_PASSWORD") {
    if (-not $settings[$key]) { throw "$key is not set in $EnvFile" }
}

$manifests = Join-Path $PSScriptRoot "k8s"

kubectl apply -f (Join-Path $manifests "00-namespace.yaml")

kubectl -n factorypulse create secret generic factorypulse-secrets `
    --from-literal=MSSQL_SA_PASSWORD=$($settings["MSSQL_SA_PASSWORD"]) `
    --from-literal=RABBITMQ_USER=$($settings["RABBITMQ_USER"]) `
    --from-literal=RABBITMQ_PASSWORD=$($settings["RABBITMQ_PASSWORD"]) `
    --dry-run=client -o yaml | kubectl apply -f -

Get-ChildItem $manifests -Filter *.yaml | Where-Object Name -ne "00-namespace.yaml" | Sort-Object Name | ForEach-Object {
    (Get-Content $_.FullName -Raw).
        Replace('${DOCKERHUB_USER}', $settings["DOCKERHUB_USER"]).
        Replace('${TAG}', $settings["TAG"]) | kubectl apply -f -
}

Write-Host ""
Write-Host "Deployed. Watch the pods with:  kubectl -n factorypulse get pods -w"
Write-Host "Add '127.0.0.1 factorypulse.local' to your hosts file, then: curl http://factorypulse.local/api/workorders"
