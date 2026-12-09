# ---- Cluster ----------------------------------------------------------------------------------------------
variable "kubeconfig_path" {
  description = "Caminho do kubeconfig."
  type        = string
  default     = "~/.kube/config"
}

variable "kube_context" {
  description = "Contexto do cluster (Kind do fcg-orchestration => kind-fcg)."
  type        = string
  default     = "kind-fcg"
}

variable "namespace" {
  description = "Namespace dos serviços FCG (criado pelo fcg-orchestration)."
  type        = string
  default     = "fcg"
}

variable "image" {
  description = "Imagem da função. No Kind: docker build + kind load docker-image <imagem> --name fcg."
  type        = string
  default     = "fcg/notifications-function:1.0.0"
}

# ---- RabbitMQ ---------------------------------------------------------------------------------------------
variable "rabbitmq_management_endpoint" {
  description = "API de gerenciamento, vista de ONDE o terraform roda (port-forward)."
  type        = string
  default     = "http://localhost:15672"
}

variable "rabbitmq_host" {
  # FQDN obrigatório: a mesma URI é usada pelo scaler do KEDA, que roda no namespace "keda". Com o nome curto
  # ("rabbitmq") o DNS do operador não acha o Service do namespace "fcg" e o ScaledObject fica Ready=False
  # ("lookup rabbitmq ... server misbehaving") — a função nunca sairia de 0 réplicas.
  description = "Host AMQP visto de DENTRO do cluster (FQDN do Service, resolvível de qualquer namespace)."
  type        = string
  default     = "rabbitmq.fcg.svc.cluster.local"
}

variable "rabbitmq_port" {
  type    = number
  default = 5672
}

variable "rabbitmq_vhost" {
  type    = string
  default = "/"
}

variable "rabbitmq_username" {
  type    = string
  default = "fcg"
}

variable "rabbitmq_password" {
  description = "Senha do broker. Passe por TF_VAR_rabbitmq_password ou terraform.tfvars (fora do git)."
  type        = string
  sensitive   = true
}

# ---- Escala (KEDA) ----------------------------------------------------------------------------------------
variable "min_replicas" {
  description = "0 = scale-to-zero: nenhum pod enquanto as filas estiverem vazias. É o ponto da migração."
  type        = number
  default     = 0
}

variable "max_replicas" {
  type    = number
  default = 5
}

variable "messages_per_replica" {
  description = "Alvo de mensagens prontas por réplica (modo QueueLength). Fila com 12 e alvo 5 => 3 réplicas."
  type        = number
  default     = 5
}

variable "cooldown_seconds" {
  description = "Tempo com filas vazias até voltar a zero réplicas."
  type        = number
  default     = 60
}

# ---- Aplicação --------------------------------------------------------------------------------------------
variable "email_from" {
  type    = string
  default = "no-reply@fiapcloudgames.com"
}

variable "otlp_endpoint" {
  description = "Coletor OTLP (Jaeger do fcg-orchestration). Vazio desliga a exportação de traces."
  type        = string
  default     = "http://jaeger:4317"
}
