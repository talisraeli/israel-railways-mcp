#!/usr/bin/env bash
# One-time Azure setup for the deploy job in .github/workflows/ci.yml.
#
# Creates the container app, lets GitHub Actions deploy it with OpenID Connect (no password stored in GitHub),
# and sets the repository's AZURE_* secrets and variables. After this, every push to main deploys.
#
# By default it reuses technion-mcp's resource group, container registry and Container Apps environment, so nothing
# new is billed apart from the app itself (which scales to zero). It gets its own GitHub Actions identity,
# israel-railways-mcp-github, so this repo can only deploy this app.
#
# On Windows, use scripts/azure-setup.ps1 instead; it does the same steps.
#
# Needs: az (az login) and gh (gh auth login), run from the repository root:
#   ./scripts/azure-setup.sh
# Override any default with an environment variable, e.g. RG=my-rg ./scripts/azure-setup.sh
set -euo pipefail

REPO="${REPO:-talisraeli/israel-railways-mcp}"
APP="${APP:-israel-railways-mcp}"
RG="${RG:-technion-mcp-rg}"
LOCATION="${LOCATION:-germanywestcentral}"
GH_IDENTITY="${GH_IDENTITY:-israel-railways-mcp-github}"
CPU="${CPU:-0.25}"
MEMORY="${MEMORY:-0.5Gi}"

say() { printf '\n==> %s\n' "$*"; }

say "Checking the shared resources in $RG"
ACR="${ACR:-$(az acr list -g "$RG" --query "[0].name" -o tsv)}"
ENV_NAME="${ENV_NAME:-$(az containerapp env list -g "$RG" --query "[0].name" -o tsv)}"
if [ -z "$ACR" ] || [ -z "$ENV_NAME" ]; then
  echo "No container registry or Container Apps environment in $RG. Set RG (or ACR and ENV_NAME) and run again." >&2
  exit 1
fi
echo "Registry: $ACR, environment: $ENV_NAME"

if az containerapp show -n "$APP" -g "$RG" --query name -o tsv >/dev/null 2>&1; then
  say "Container app $APP already exists"
else
  say "Creating container app $APP (the first image is built in the cloud from the Dockerfile)"
  az containerapp up -n "$APP" -g "$RG" -l "$LOCATION" \
    --environment "$ENV_NAME" --registry-server "$ACR.azurecr.io" \
    --source . --ingress external --target-port 8080
fi

say "Sizing $APP to $CPU CPU and $MEMORY memory"
az containerapp update -n "$APP" -g "$RG" --cpu "$CPU" --memory "$MEMORY" >/dev/null

say "Letting GitHub Actions deploy $REPO"
APP_ID="$(az ad app list --display-name "$GH_IDENTITY" --query "[0].appId" -o tsv)"
if [ -z "$APP_ID" ]; then
  APP_ID="$(az ad app create --display-name "$GH_IDENTITY" --query appId -o tsv)"
fi
SP_ID="$(az ad sp list --filter "appId eq '$APP_ID'" --query "[0].id" -o tsv)"
if [ -z "$SP_ID" ]; then
  SP_ID="$(az ad sp create --id "$APP_ID" --query id -o tsv)"
fi

# GitHub puts the owner's and repo's numeric ids in the token subject, so a recreated repo with the same name can't match.
OWNER_ID="$(gh api "repos/$REPO" --jq .owner.id)"
REPO_ID="$(gh api "repos/$REPO" --jq .id)"
OWNER="${REPO%%/*}"
NAME="${REPO##*/}"
CREDENTIAL="github-$NAME-main"
if [ -z "$(az ad app federated-credential list --id "$APP_ID" --query "[?name=='$CREDENTIAL'].name" -o tsv)" ]; then
  az ad app federated-credential create --id "$APP_ID" --parameters "{
    \"name\": \"$CREDENTIAL\",
    \"issuer\": \"https://token.actions.githubusercontent.com\",
    \"subject\": \"repo:$OWNER@$OWNER_ID/$NAME@$REPO_ID:ref:refs/heads/main\",
    \"audiences\": [\"api://AzureADTokenExchange\"]
  }" >/dev/null
fi

# Least access: push images to the registry, update this one app.
ACR_ID="$(az acr show -n "$ACR" --query id -o tsv)"
CA_ID="$(az containerapp show -n "$APP" -g "$RG" --query id -o tsv)"
for ROLE_SCOPE in "AcrPush|$ACR_ID" "Contributor|$CA_ID"; do
  ROLE="${ROLE_SCOPE%%|*}"
  SCOPE="${ROLE_SCOPE#*|}"
  if [ -z "$(az role assignment list --assignee "$SP_ID" --role "$ROLE" --scope "$SCOPE" --query "[0].id" -o tsv)" ]; then
    # Object id and type, so a just-created identity doesn't have to show up in a directory lookup first.
    az role assignment create --assignee-object-id "$SP_ID" --assignee-principal-type ServicePrincipal \
      --role "$ROLE" --scope "$SCOPE" >/dev/null
  fi
done

say "Setting the repository's secrets and variables"
gh secret set AZURE_CLIENT_ID -R "$REPO" -b "$APP_ID"
gh secret set AZURE_TENANT_ID -R "$REPO" -b "$(az account show --query tenantId -o tsv)"
gh secret set AZURE_SUBSCRIPTION_ID -R "$REPO" -b "$(az account show --query id -o tsv)"
gh variable set AZURE_CONTAINER_APP -R "$REPO" -b "$APP"
gh variable set AZURE_RESOURCE_GROUP -R "$REPO" -b "$RG"
gh variable set AZURE_ACR_NAME -R "$REPO" -b "$ACR"

FQDN="$(az containerapp show -n "$APP" -g "$RG" --query properties.configuration.ingress.fqdn -o tsv)"
say "Done. Health check: https://$FQDN/health  MCP endpoint: https://$FQDN/mcp"
echo "The next push to main deploys through GitHub Actions. To deploy now: gh workflow run CI -R $REPO --ref main"
