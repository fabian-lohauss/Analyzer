# Azure deployment

The Analyzer runs on Azure Container Apps Consumption in West Europe. Its HTTPS URL stays available while the app scales to zero. The first request after idle starts a replica; a cold start under one minute is a target, not a guarantee. A fresh analysis can take longer because it fetches WDSF pages.

The deployment uses a private image in GitHub Container Registry (GHCR). It reuses the existing `cache` container in `wdsfwdsfanalyzerxv3itwfe` without redeploying or changing the storage account or cache. It adds a **private** `data-protection` container for ASP.NET Core keys so forms remain usable after a restart. A user-assigned managed identity has Blob Data Contributor on those two containers. The cache's existing anonymous blob-read policy is unchanged.

## One-time setup

1. Keep the existing `wdsf-analyzer-rg` resource group, storage account, and `cache` container. The template expects all three to exist and uses incremental deployment. Have a subscription administrator register `Microsoft.App` and `Microsoft.ManagedIdentity` if they are not already registered.
2. Keep the existing GitHub-to-Azure OIDC federation for `repo:fabian-lohauss/Analyzer:environment:production`. The GitHub Actions identity needs permission to deploy in the resource group and create role assignments on the two containers and the registry secret. The existing resource-group Owner assignment satisfies these requirements. The application's own managed identity is separate.
3. Configure the GitHub `production` environment:

   | Kind | Name | Value |
   | --- | --- | --- |
   | Variable | `AZURE_CLIENT_ID` | Azure OIDC identity client ID |
   | Variable | `AZURE_TENANT_ID` | Azure tenant ID for the subscription |
   | Variable | `AZURE_SUBSCRIPTION_ID` | Target subscription ID |
   | Variable | `AZURE_RESOURCE_GROUP` | `wdsf-analyzer-rg` |
   | Variable | `AZURE_APP_NAME` | Container App name, e.g. `wdsf-analyzer` |
   | Variable | `AZURE_STORAGE_ACCOUNT_NAME` | `wdsfwdsfanalyzerxv3itwfe` |
   | Variable | `GHCR_PULL_USERNAME` | GitHub login of the pull-token owner |
   | Variable | `AZURE_GHCR_KEY_VAULT_NAME` | `kvwdsfanalyzer`, the existing RBAC-enabled vault in the same group |

4. Store a classic GitHub PAT with `read:packages` as `GHCR-PACKAGE-READ` in that Key Vault. The template gives the app identity the Key Vault Secrets User role on that secret only. The token stays out of GitHub Actions; CI publishes with its built-in `GITHUB_TOKEN`. The pull-token owner needs access to the private `ghcr.io/fabian-lohauss/analyzer` package (and SSO authorization if required). New GHCR packages default to private; if the package already exists, confirm it is private and gives this repository Actions write access. Rotate the token before expiry by adding a new version of the same Key Vault secret. Verify a fresh image pull before revoking the old token: a cold start may need to pull the image again.

## Deploy and verify

A push to `master` or a manual run of **Deploy to Azure** tests the code, publishes a versioned image, and deploys a single active revision pinned to the image digest. The workflow summary shows the digest and the HTTPS URL. It checks `/health` and the landing page; rendering the search form exercises the private Blob-backed key ring. The public URL is not the former App Service URL.

After the first deployment, try a cached analysis and its cell details, then a refresh from WDSF. To measure cold readiness, stop sending requests (including uptime checks), wait until Azure reports zero replicas, then time a new request to the landing page:

```bash
curl --silent --show-error --fail --output /dev/null --max-time 60 \
  --write-out 'HTTP %{http_code}; total %{time_total}s\n' "https://<app-fqdn>/"
```

The app starts with 0.25 vCPU, 0.5 GiB RAM, and 0–1 replicas. Check memory during a fresh analysis before increasing the allocation. If a browser form made before scale-to-zero can still be submitted after waking, the persistent key ring is working across restarts.

## Operations

- Leave the app deployed; at zero replicas there is no Container Apps compute charge. Blob storage, traffic, and any separately configured registry or monitoring services may still be billed. The template does not create an Azure registry or Log Analytics workspace.
- Keep deployed image digests tagged in GHCR so Azure can pull them on a cold start, and retain at least one tested previous image. To roll back, update the Container App to the prior digest in Azure and rerun the smoke checks. A later successful workflow run replaces that rollback.
- The new deployment does not recreate or delete legacy App Service resources. If any still exist, inspect and remove them separately only when no longer needed. Do not delete the resource group to stop compute; it holds the cache.
- If Azure sign-in reports “No subscriptions found,” confirm the configured tenant owns the subscription and the federated principal still has the resource-group role assignment. If the new app starts but the landing-page check initially fails, allow time for the new container-scoped role assignments to propagate and retry.

Local development continues to use `App_Data/cache` unless `Storage__ServiceUri` is configured. To run the image locally with HTTP and the file cache:

```bash
docker build -t wdsf-analyzer .
docker run --rm -p 8080:8080 -e ASPNETCORE_ENVIRONMENT=Development wdsf-analyzer
```
