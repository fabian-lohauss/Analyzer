targetScope = 'resourceGroup'

@description('Container App name.')
@minLength(2)
@maxLength(32)
param appName string

param location string = resourceGroup().location

@description('Existing storage account in this resource group.')
param storageAccountName string

@description('Private GHCR image reference pinned to a digest.')
param image string

param registryUsername string

@description('Existing RBAC-enabled Key Vault in this resource group.')
param registryVaultName string

var cacheContainerName = 'cache'
var keyContainerName = 'data-protection'
var registrySecretName = 'ghcr-pull-token'
var vaultSecretName = 'GHCR-PACKAGE-READ'

resource registryVault 'Microsoft.KeyVault/vaults@2023-07-01' existing = {
  name: registryVaultName
}

resource storage 'Microsoft.Storage/storageAccounts@2025-06-01' existing = {
  name: storageAccountName
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2025-06-01' existing = {
  parent: storage
  name: 'default'
}

resource keyContainer 'Microsoft.Storage/storageAccounts/blobServices/containers@2025-06-01' = {
  parent: blobService
  name: keyContainerName
  properties: {
    publicAccess: 'None'
  }
}

resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${appName}-identity'
  location: location
}

module registrySecretAccess './registry-secret-role-assignment.bicep' = {
  name: '${appName}-registry-secret-access'
  params: {
    vaultName: registryVault.name
    secretName: vaultSecretName
    principalId: identity.properties.principalId
  }
}

module blobAccess './blob-role-assignment.bicep' = [for container in [cacheContainerName, keyContainerName]: {
  name: '${appName}-${container}-blob-access'
  params: {
    storageName: storage.name
    containerName: container
    principalId: identity.properties.principalId
  }
  dependsOn: [
    keyContainer
  ]
}]

resource environment 'Microsoft.App/managedEnvironments@2025-01-01' = {
  name: '${appName}-env'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'none'
    }
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
  }
}

resource app 'Microsoft.App/containerApps@2025-01-01' = {
  name: appName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${identity.id}': {}
    }
  }
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        allowInsecure: false
        targetPort: 8080
        transport: 'auto'
      }
      secrets: [
        {
          name: registrySecretName
          keyVaultUrl: uri(registryVault.properties.vaultUri, 'secrets/${vaultSecretName}')
          identity: identity.id
        }
      ]
      registries: [
        {
          server: 'ghcr.io'
          username: registryUsername
          passwordSecretRef: registrySecretName
        }
      ]
    }
    template: {
      containers: [
        {
          name: 'analyzer'
          image: image
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: [
            {
              name: 'Ingress__TerminatesHttps'
              value: 'true'
            }
            {
              name: 'Storage__ServiceUri'
              value: storage.properties.primaryEndpoints.blob
            }
            {
              name: 'Storage__ContainerName'
              value: cacheContainerName
            }
            {
              name: 'Storage__ManagedIdentityClientId'
              value: identity.properties.clientId
            }
            {
              name: 'Storage__DataProtectionContainerName'
              value: keyContainer.name
            }
          ]
          probes: [for probeType in ['Startup', 'Readiness', 'Liveness']: {
            type: probeType
            httpGet: {
              path: '/health'
              port: 8080
            }
            periodSeconds: probeType == 'Startup' ? 2 : 10
            failureThreshold: probeType == 'Startup' ? 30 : 3
          }]
        }
      ]
      scale: {
        minReplicas: 0
        maxReplicas: 1
        rules: [
          {
            name: 'http'
            http: {
              metadata: {
                concurrentRequests: '10'
              }
            }
          }
        ]
      }
    }
  }
  dependsOn: [
    blobAccess
    registrySecretAccess
  ]
}

output appUrl string = 'https://${app.properties.configuration.ingress.fqdn}'
