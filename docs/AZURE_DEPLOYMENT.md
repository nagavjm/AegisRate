# AegisRate Azure & Kubernetes Deployment Guide

## 1. Azure Portal Setup Checklist

Create the following resources in the **same Azure Region and Resource Group** (e.g., `rg-aegisrate-prod`):

1. **Azure Container Registry (ACR)** — SKU: `Basic`
   - Note down the **Login Server** (e.g., `<name>.azurecr.io`).
2. **Azure Kubernetes Service (AKS)** — Attach the ACR created above (`--attach-acr` or under Integrations in the Portal).
   - Note down the **Cluster Name** and **Resource Group**.
3. **Azure Managed Redis** (or Azure Cache for Redis) — Enable **TLS 1.2+** (default).
   - Note down the **Host Name**, **TLS Port** (`6380` or `10000`), and store the **Connection String** safely (do **not** commit it to Git).
4. **Azure Key Vault** — Permission model: **Azure RBAC**.
   - Note down the **Vault URI** (`https://<vault-name>.vault.azure.net/`).
   - Add secret `Redis--ConnectionString`.
5. **Application Insights** — Workspace-based.
   - Note down the **Connection String** (or store it in Key Vault / Kubernetes Secret).

## 2. Build & Push Docker Image to ACR

```bash
az acr login --name <acr-name>
docker build -t <acr-name>.azurecr.io/aegisrate-api:latest .
docker push <acr-name>.azurecr.io/aegisrate-api:latest
```

## 3. Deploy to Kubernetes (`k8s/`)

1. Update the `image:` field in `k8s/deployment.yaml` with your `<acr-name>.azurecr.io/aegisrate-api:latest`.
2. Create the Kubernetes Secret **without committing real values**:

```bash
kubectl create secret generic aegisrate-secrets \
  --from-literal=Redis__ConnectionString="<your-azure-managed-redis-connection-string>" \
  --from-literal=ApplicationInsights__ConnectionString="<your-app-insights-connection-string>"
```

3. Apply manifests:

```bash
kubectl apply -f k8s/configmap.yaml
kubectl apply -f k8s/deployment.yaml
kubectl apply -f k8s/service.yaml
kubectl get pods -l app=aegisrate
kubectl get svc aegisrate-service
```

## 4. Monitoring & Metrics

`AegisRateMetrics` emits `System.Diagnostics.Metrics` instruments under meter `"AegisRate"`:

- `aegisrate.requests.total`
- `aegisrate.requests.allowed`
- `aegisrate.requests.rejected`
- `aegisrate.ratelimit.hits`
- `aegisrate.redis.latency.ms`
- `aegisrate.redis.failures`
- `aegisrate.cache.hits`
- `aegisrate.cache.misses`
- `aegisrate.cache.expirations`

### Sample Application Insights KQL Query

```kusto
customMetrics
| where name in ("aegisrate.requests.allowed", "aegisrate.requests.rejected", "aegisrate.cache.hits", "aegisrate.cache.misses")
| summarize total = sum(value) by name, bin(timestamp, 1m)
| order by timestamp desc
```
