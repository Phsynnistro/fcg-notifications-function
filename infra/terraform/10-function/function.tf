# ---------------------------------------------------------------------------------------------------------
# A função no cluster: Secret + ConfigMap + Deployment com 0 réplicas, e o KEDA decidindo quantas rodar.
#
#   fila vazia ──▶ KEDA mantém 0 pods (nenhum container ocioso: era o problema do enunciado)
#   chega mensagem ──▶ KEDA vê "ready > 0" (activation) ──▶ 1 pod ──▶ Functions Host consome
#   fila cresce ──▶ réplicas = ceil(mensagens / messages_per_replica), até max_replicas
#   filas vazias por cooldown_seconds ──▶ volta a 0
# ---------------------------------------------------------------------------------------------------------
locals {
  app_name = "notifications-function"

  labels = {
    "app.kubernetes.io/name"       = local.app_name
    "app.kubernetes.io/part-of"    = "fcg"
    "app.kubernetes.io/component"  = "serverless-function"
    "app.kubernetes.io/managed-by" = "terraform"
  }

  # URI amqp:// usada pelo gatilho (host do Functions) E pelo scaler do KEDA. vhost "/" = caminho vazio.
  amqp_vhost      = var.rabbitmq_vhost == "/" ? "" : urlencode(var.rabbitmq_vhost)
  amqp_connection = "amqp://${urlencode(var.rabbitmq_username)}:${urlencode(var.rabbitmq_password)}@${var.rabbitmq_host}:${var.rabbitmq_port}/${local.amqp_vhost}"
}

resource "kubernetes_secret_v1" "rabbitmq" {
  metadata {
    name      = "${local.app_name}-rabbitmq"
    namespace = var.namespace
    labels    = local.labels
  }

  # A chave tem o MESMO nome da setting usada no código: ConnectionStringSetting = "RabbitMqConnection".
  data = {
    RabbitMqConnection = local.amqp_connection
  }
}

resource "kubernetes_config_map_v1" "settings" {
  metadata {
    name      = "${local.app_name}-settings"
    namespace = var.namespace
    labels    = local.labels
  }

  data = merge(
    {
      UserCreatedQueueName      = rabbitmq_queue.main["user-created"].name
      PaymentProcessedQueueName = rabbitmq_queue.main["payment-processed"].name
      Email__From               = var.email_from
      # Sem Azure Storage: gatilho RabbitMQ não precisa. A string vazia evita que o host tente usá-la.
      AzureWebJobsStorage = ""
    },
    var.otlp_endpoint == "" ? {} : {
      OTEL_EXPORTER_OTLP_ENDPOINT = var.otlp_endpoint
      OTEL_SERVICE_NAME           = local.app_name
    }
  )
}

resource "kubernetes_deployment_v1" "function" {
  metadata {
    name      = local.app_name
    namespace = var.namespace
    labels    = local.labels
    annotations = {
      "kubernetes.io/change-cause" = "terraform apply: ${var.image}"
    }
  }

  # Quem manda nas réplicas é o KEDA (via HPA que ele cria). O Terraform só cria o Deployment em 0
  # e depois ignora o campo; senão cada apply "brigaria" com o autoscaler.
  lifecycle {
    ignore_changes = [spec[0].replicas]
  }

  wait_for_rollout = false

  spec {
    replicas = var.min_replicas

    selector {
      match_labels = {
        "app.kubernetes.io/name" = local.app_name
      }
    }

    template {
      metadata {
        labels = local.labels
      }

      spec {
        # Processamento em andamento termina antes do SIGKILL (scale-in não corta e-mail no meio).
        termination_grace_period_seconds = 30

        security_context {
          run_as_non_root = true
          run_as_user     = 1654 # usuário "app" da imagem base
          run_as_group    = 1654
        }

        container {
          name              = "function"
          image             = var.image
          image_pull_policy = "IfNotPresent"

          port {
            name           = "http"
            container_port = 8080
          }

          env_from {
            config_map_ref {
              name = kubernetes_config_map_v1.settings.metadata[0].name
            }
          }

          env_from {
            secret_ref {
              name = kubernetes_secret_v1.rabbitmq.metadata[0].name
            }
          }

          resources {
            requests = {
              cpu    = "100m"
              memory = "192Mi"
            }
            limits = {
              cpu    = "500m"
              memory = "384Mi"
            }
          }

          # O host do Functions responde 200 em "/" quando está de pé (testado na imagem 4-dotnet-isolated10.0).
          startup_probe {
            http_get {
              path = "/"
              port = "http"
            }
            period_seconds    = 2
            failure_threshold = 30
          }

          liveness_probe {
            http_get {
              path = "/"
              port = "http"
            }
            period_seconds = 15
          }

          security_context {
            allow_privilege_escalation = false
            capabilities {
              drop = ["ALL"]
            }
          }
        }
      }
    }
  }
}

# Credenciais do KEDA para ler o tamanho das filas: reaproveita a MESMA Secret da função.
resource "kubernetes_manifest" "trigger_auth" {
  manifest = {
    apiVersion = "keda.sh/v1alpha1"
    kind       = "TriggerAuthentication"
    metadata = {
      name      = "${local.app_name}-rabbitmq"
      namespace = var.namespace
      labels    = local.labels
    }
    spec = {
      secretTargetRef = [{
        parameter = "host"
        name      = kubernetes_secret_v1.rabbitmq.metadata[0].name
        key       = "RabbitMqConnection"
      }]
    }
  }
}

resource "kubernetes_manifest" "scaled_object" {
  manifest = {
    apiVersion = "keda.sh/v1alpha1"
    kind       = "ScaledObject"
    metadata = {
      name      = local.app_name
      namespace = var.namespace
      labels    = local.labels
    }
    spec = {
      scaleTargetRef = {
        name = kubernetes_deployment_v1.function.metadata[0].name
      }
      minReplicaCount = var.min_replicas
      maxReplicaCount = var.max_replicas
      pollingInterval = 5
      cooldownPeriod  = var.cooldown_seconds

      # Um gatilho por fila; o KEDA escala pelo MAIOR dos dois.
      triggers = [
        for key, queue in rabbitmq_queue.main : {
          type = "rabbitmq"
          name = key
          metadata = {
            protocol        = "amqp"
            queueName       = queue.name
            mode            = "QueueLength"
            value           = tostring(var.messages_per_replica)
            activationValue = "0"
          }
          authenticationRef = {
            name = kubernetes_manifest.trigger_auth.manifest.metadata.name
          }
        }
      ]
    }
  }
}
