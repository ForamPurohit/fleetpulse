#!/bin/sh
# Seeds dev secrets into Vault (KV v2). Dev mode only.
set -e
export VAULT_ADDR=http://vault:8200
export VAULT_TOKEN=dev-root-token
until vault status >/dev/null 2>&1; do echo "waiting for vault..."; sleep 1; done

vault kv put secret/fleetpulse \
  ConnectionStrings__Default="Host=postgres;Port=5432;Database=fleetpulse;Username=fleetpulse;Password=fleetpulse" \
  Redis__Connection="redis:6379" \
  Telemetry__DeviceKey="dev-device-key"

echo "Vault seeded."
