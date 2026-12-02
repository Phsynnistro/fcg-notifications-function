# ---------------------------------------------------------------------------------------------------------
# Topologia do broker como código.
#
# Na Fase 2 quem criava fila e binding era o MassTransit, ao subir o consumer. A função não usa MassTransit
# e, com scale-to-zero, pode NEM ESTAR RODANDO quando o evento é publicado. Se a fila não existisse antes,
# o exchange fanout descartaria a mensagem (ninguém ligado a ele) => e-mail perdido. Logo, a fila precisa
# existir independentemente da função: é infraestrutura, e infraestrutura fica no Terraform.
#
#   UsersAPI ──publish──▶ [fcg.user-created] (fanout) ──▶ notifications-fn.user-created ──dead-letter──▶ ….dlq
#   PaymentsAPI ─publish─▶ [fcg.payment-processed] ─┬──▶ notifications-fn.payment-processed ──▶ ….dlq
#                                                   └──▶ catalog.payment-processed (CatalogAPI, inalterado)
#
# Nomes NOVOS (prefixo notifications-fn) em vez de reaproveitar notifications.*: as filas antigas foram
# declaradas pelo MassTransit SEM argumentos de DLQ, e o RabbitMQ recusa redeclarar uma fila com argumentos
# diferentes (PRECONDITION_FAILED). Bônus: permite rodar as duas versões em paralelo na migração.
# ---------------------------------------------------------------------------------------------------------
locals {
  subscriptions = {
    user-created = {
      exchange = "fcg.user-created"
      queue    = "notifications-fn.user-created"
    }
    payment-processed = {
      exchange = "fcg.payment-processed"
      queue    = "notifications-fn.payment-processed"
    }
  }
}

# O exchange é do PUBLICADOR (contrato do evento). Declaramos com as MESMAS propriedades que o MassTransit
# usa (fanout, durável), então a declaração é idempotente e a função pode ser implantada antes dos serviços.
# CUIDADO: terraform destroy remove o exchange e, com ele, os bindings de outros consumidores (CatalogAPI).
# Em ambiente compartilhado, rode antes: terraform state rm 'rabbitmq_exchange.events'
resource "rabbitmq_exchange" "events" {
  for_each = local.subscriptions

  name  = each.value.exchange
  vhost = var.rabbitmq_vhost

  settings {
    type        = "fanout"
    durable     = true
    auto_delete = false
  }
}

# Dead-letter queue: destino das mensagens que esgotaram as tentativas. Nada se perde em silêncio:
# dá para inspecionar no painel (Queues › ….dlq › Get messages) e reprocessar movendo de volta (shovel).
resource "rabbitmq_queue" "dlq" {
  for_each = local.subscriptions

  name  = "${each.value.queue}.dlq"
  vhost = var.rabbitmq_vhost

  settings {
    durable        = true
    auto_delete    = false
    arguments_json = jsonencode({ "x-queue-type" = "classic" })
  }
}

resource "rabbitmq_queue" "main" {
  for_each = local.subscriptions

  name  = each.value.queue
  vhost = var.rabbitmq_vhost

  settings {
    durable     = true
    auto_delete = false
    # reject sem requeue => RabbitMQ republica no exchange default ("") com a routing key da DLQ.
    # x-queue-type explícito: o RabbitMQ 4 devolve esse argumento mesmo quando omitido; sem declará-lo,
    # todo plan acusaria diferença e mandaria RECRIAR a fila (perdendo as mensagens). Achado testando.
    arguments_json = jsonencode({
      "x-queue-type"              = "classic"
      "x-dead-letter-exchange"    = ""
      "x-dead-letter-routing-key" = rabbitmq_queue.dlq[each.key].name
    })
  }
}

resource "rabbitmq_binding" "main" {
  for_each = local.subscriptions

  source           = rabbitmq_exchange.events[each.key].name
  vhost            = var.rabbitmq_vhost
  destination      = rabbitmq_queue.main[each.key].name
  destination_type = "queue"
  routing_key      = "" # fanout ignora routing key
}
