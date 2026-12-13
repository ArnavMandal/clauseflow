# Deploying ClauseFlow to Azure

This sets up a Linux App Service running the API, Azure Database for PostgreSQL Flexible Server,
and a workspace-based Application Insights resource. Every step uses the `az` CLI.

> **Cost:** App Service B1 and a Burstable B1ms PostgreSQL server cost money while they exist.
> Check current pricing (the Azure free account includes some PostgreSQL Flexible Server hours), and
> delete the resource group when you're done (last step).

## 0. Variables

```bash
az login
RG=clauseflow-rg
LOC=eastus
APP=clauseflow-$RANDOM            # must be globally unique
PG=clauseflow-pg-$RANDOM          # must be globally unique
PG_USER=clauseflow
PG_PASS='<generate-a-strong-password>'
az group create -n $RG -l $LOC
```

## 1. PostgreSQL

```bash
az postgres flexible-server create -g $RG -n $PG -l $LOC \
  --tier Burstable --sku-name Standard_B1ms --storage-size 32 --version 17 \
  --admin-user $PG_USER --admin-password "$PG_PASS" \
  --public-access 0.0.0.0           # allow access from Azure services only

az postgres flexible-server db create -g $RG -s $PG -d clauseflow
```

`0.0.0.0` adds the "allow Azure services" firewall rule. For production, use VNet integration or
private endpoints instead.

## 2. Application Insights

```bash
az extension add -n application-insights --upgrade
az monitor log-analytics workspace create -g $RG -n clauseflow-logs -l $LOC
AI_CONN=$(az monitor app-insights component create -g $RG -a clauseflow-ai -l $LOC \
  --workspace clauseflow-logs --query connectionString -o tsv)
```

## 3. App Service

```bash
az appservice plan create -g $RG -n clauseflow-plan --is-linux --sku B1
az webapp create -g $RG -p clauseflow-plan -n $APP --runtime "DOTNETCORE:10.0"

az webapp config appsettings set -g $RG -n $APP --settings \
  "ConnectionStrings__Postgres=Host=$PG.postgres.database.azure.com;Database=clauseflow;Username=$PG_USER;Password=$PG_PASS;SslMode=Require" \
  "APPLICATIONINSIGHTS_CONNECTION_STRING=$AI_CONN" \
  "Analysis__Provider=rules"

az webapp config set -g $RG -n $APP --generic-configurations '{"healthCheckPath": "/health"}'
```

To use Claude, set `Analysis__Provider=claude` and `ANTHROPIC_API_KEY` as app settings. For
production, store the key in Key Vault and reference it with
`@Microsoft.KeyVault(SecretUri=...)` instead of a plain setting.

## 4. Deploy

```bash
dotnet publish src/ClauseFlow.Api -c Release -o publish
(cd publish && zip -qr ../clauseflow.zip .)
az webapp deploy -g $RG -n $APP --src-path clauseflow.zip --type zip
```

The schema is created by EF Core migrations on startup. Then check that the app is up:

```bash
curl https://$APP.azurewebsites.net/health
open https://$APP.azurewebsites.net/swagger
```

## 5. Monitoring

In the Azure portal, open **Application Insights → clauseflow-ai**:
- **Performance:** request latency per endpoint.
- **Failures:** 5xx responses and exceptions, including analyzer failures (502).
- **Metrics → Custom (azure.applicationinsights):** `clauseflow.analysis.duration` and the other
  `clauseflow.*` metrics.
- **Logs:** for example, `requests | summarize percentile(duration, 95) by name`.

## 6. Clean up

```bash
az group delete -n $RG --yes --no-wait
```
