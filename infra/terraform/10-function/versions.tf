terraform {
  required_version = ">= 1.9"

  required_providers {
    kubernetes = {
      source  = "hashicorp/kubernetes"
      version = "~> 3.0"
    }
    rabbitmq = {
      source  = "cyrilgdn/rabbitmq"
      version = "~> 1.10"
    }
  }
}

provider "kubernetes" {
  config_path    = pathexpand(var.kubeconfig_path)
  config_context = var.kube_context
}

# Fala com a API HTTP de gerenciamento do RabbitMQ. No Kind, exponha com:
#   kubectl -n fcg port-forward svc/rabbitmq 15672:15672
provider "rabbitmq" {
  endpoint = var.rabbitmq_management_endpoint
  username = var.rabbitmq_username
  password = var.rabbitmq_password
}
