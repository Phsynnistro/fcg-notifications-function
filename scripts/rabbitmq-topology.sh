#!/bin/sh
# Declara exchanges, filas, DLQs e bindings da função pela API HTTP do RabbitMQ.
# É o MESMO desenho de infra/terraform/10-function/rabbitmq.tf, para ambientes sem Terraform
# (docker compose do fcg-orchestration). Idempotente: pode rodar a cada "docker compose up".
#   RABBITMQ_API=http://rabbitmq:15672 RABBITMQ_USER=fcg RABBITMQ_PASS=... ./scripts/rabbitmq-topology.sh
# POSIX sh + curl: roda na imagem curlimages/curl.
set -eu

API="${RABBITMQ_API:-http://localhost:15672}/api"
AUTH="${RABBITMQ_USER:-fcg}:${RABBITMQ_PASS:-fcg_dev_pwd}"
VHOST="%2F"

call() { # método caminho corpo
  curl -fsS -u "$AUTH" -H 'content-type: application/json' -X "$1" "$API/$2" -d "$3" >/dev/null
}

for name in user-created payment-processed; do
  exchange="fcg.$name"
  queue="notifications-fn.$name"
  call PUT  "exchanges/$VHOST/$exchange" '{"type":"fanout","durable":true,"auto_delete":false}'
  call PUT  "queues/$VHOST/$queue.dlq"   '{"durable":true,"auto_delete":false,"arguments":{"x-queue-type":"classic"}}'
  call PUT  "queues/$VHOST/$queue" \
    "{\"durable\":true,\"auto_delete\":false,\"arguments\":{\"x-queue-type\":\"classic\",\"x-dead-letter-exchange\":\"\",\"x-dead-letter-routing-key\":\"$queue.dlq\"}}"
  call POST "bindings/$VHOST/e/$exchange/q/$queue" '{"routing_key":""}'
  echo "✔ $exchange → $queue (DLQ $queue.dlq)"
done
