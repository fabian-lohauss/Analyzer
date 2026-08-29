# Azure deployment

The application runs on Azure App Service and uses a public Azure Blob container for its cache. Individual cached pages can be read anonymously because their source data is public. Container listing is not public, and only the App Service managed identities can write blobs.

## One-time setup

1. Create an Azure resource group.
2. Create a Microsoft Entra application or user-assigned identity for GitHub Actions and configure a federated credential for `fabian-lohauss/Analyzer` and the `production` GitHub environment.
3. Confirm that the identity and target subscription belong to the same Microsoft Entra tenant.
4. Grant the identity's service principal Owner on the resource group. The infrastructure deployment creates managed-identity role assignments, which require `Microsoft.Authorization/roleAssignments/write`. For an app registration, use its service principal object ID for the role assignment, not the application/client ID:

    ```bash
    subscription_id="<subscription-id>"
    resource_group="<resource-group>"
    client_id="<application-client-id>"

    az account set --subscription "$subscription_id"
    subscription_tenant_id=$(az account show --query tenantId --output tsv)
    service_principal_id=$(az ad sp show --id "$client_id" --query id --output tsv)
    resource_group_id=$(az group show --name "$resource_group" --query id --output tsv)

    az role assignment create \
       --assignee-object-id "$service_principal_id" \
       --assignee-principal-type ServicePrincipal \
       --role Owner \
       --scope "$resource_group_id"
    ```

    Use `subscription_tenant_id` as `AZURE_TENANT_ID`.
5. Add these GitHub environment variables under the `production` environment:

   | Variable | Value |
   | --- | --- |
   | `AZURE_CLIENT_ID` | Client ID of the federated identity |
   | `AZURE_TENANT_ID` | Microsoft Entra tenant ID |
   | `AZURE_SUBSCRIPTION_ID` | Azure subscription ID |
   | `AZURE_RESOURCE_GROUP` | Existing resource group name |
   | `AZURE_APP_NAME` | Globally unique App Service name |

The identity uses OpenID Connect, so no Azure client secret or publish profile is stored in GitHub.

## Troubleshooting OIDC login

`Error: No subscriptions found for ...` means Entra authenticated the federated identity, but Azure CLI could not find a subscription that the service principal can access. This is different from a federated credential mismatch, which reports an `AADSTS70021` or `AADSTS700213` error.

From an Azure CLI session with permission to inspect the subscription, verify the workflow values and RBAC assignment:

```bash
subscription_id="<AZURE_SUBSCRIPTION_ID>"
tenant_id="<AZURE_TENANT_ID>"
client_id="<AZURE_CLIENT_ID>"
resource_group="<AZURE_RESOURCE_GROUP>"

az account show --subscription "$subscription_id" \
   --query "{subscriptionId:id, tenantId:tenantId}" \
   --output table

service_principal_id=$(az ad sp show --id "$client_id" --query id --output tsv)
az role assignment list \
   --assignee-object-id "$service_principal_id" \
   --scope "/subscriptions/$subscription_id/resourceGroups/$resource_group" \
   --include-inherited \
   --query "[].{role:roleDefinitionName, scope:scope}" \
   --output table
```

The tenant reported by `az account show` must equal `tenant_id`, and the role list must include `Owner` at the resource-group scope (or a parent scope). If the role was just added, wait several minutes for Azure RBAC propagation before rerunning the workflow. Also verify that the variables are defined on the GitHub `production` environment, because environment variables override repository variables with the same names.

## Deployment

Push to `master` or run the **Deploy to Azure** workflow manually. The workflow restores, tests, publishes, provisions the resources, deploys to the staging slot, checks `/health`, and swaps staging into production.

Local development needs no Azure configuration and continues to use `App_Data/cache`. To use Blob Storage locally, set `Storage__ServiceUri` and authenticate with Azure CLI or Visual Studio credentials.