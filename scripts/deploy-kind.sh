#!/usr/bin/env bash
# Sobe a função no cluster Kind do fcg-orchestration: imagem → kind load → Terraform (KEDA + função).
#
# Pré-requisitos: ambiente do fcg-orchestration no ar (namespace fcg, rabbitmq, jaeger),
#                 docker, kind, kubectl, terraform >= 1.9.
# Uso:            TF_VAR_rabbitmq_password=fcg_dev_pwd ./scripts/deploy-kind.sh
set -euo pipefail

KIND_NAME="${KIND_NAME:-fcg}"
IMAGE="${IMAGE:-fcg/notifications-function:1.0.0}"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
: "${TF_VAR_rabbitmq_password:?defina TF_VAR_rabbitmq_password (senha do RabbitMQ do cluster)}"

step() { printf '\n\033[1;34m==> %s\033[0m\n' "$*"; }

step "Build da imagem $IMAGE (roda os testes no estágio 'test' antes)"
docker build --target test "$ROOT"
docker build -t "$IMAGE" "$ROOT"

step "Carregando a imagem no Kind ($KIND_NAME)"
kind load docker-image "$IMAGE" --name "$KIND_NAME"

step "Stack 00: KEDA"
terraform -chdir="$ROOT/infra/terraform/00-keda" init -input=false
terraform -chdir="$ROOT/infra/terraform/00-keda" apply -input=false -auto-approve

step "Port-forward da API de gerenciamento do RabbitMQ (o provider rabbitmq do Terraform fala com ela)"
kubectl -n fcg port-forward svc/rabbitmq 15672:15672 >/dev/null 2>&1 &
PF_PID=$!
trap 'kill $PF_PID 2>/dev/null || true' EXIT
sleep 3

step "Stack 10: filas, DLQs, bindings, Deployment e ScaledObject"
terraform -chdir="$ROOT/infra/terraform/10-function" init -input=false
terraform -chdir="$ROOT/infra/terraform/10-function" apply -input=false -auto-approve -var "image=$IMAGE"

step "Pronto. Réplicas devem estar em 0 (scale-to-zero):"
kubectl -n fcg get deploy,scaledobject -l app.kubernetes.io/name=notifications-function
