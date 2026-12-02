# ---------------------------------------------------------------------------------------------------------
# Stack 00 — PLATAFORMA: instala o KEDA (Kubernetes Event-Driven Autoscaling) no cluster.
#
# Por que separado da função? 1) KEDA é do CLUSTER, não da função: instala-se uma vez e serve a todas.
# 2) Limitação real do Terraform: o kubernetes_manifest da stack 10 precisa que os CRDs do KEDA
#    (ScaledObject, TriggerAuthentication) JÁ existam na hora do PLAN. Na mesma stack, o primeiro plan falha.
# ---------------------------------------------------------------------------------------------------------
terraform {
  required_version = ">= 1.9"

  required_providers {
    helm = {
      source  = "hashicorp/helm"
      version = "~> 3.0"
    }
  }
}

provider "helm" {
  kubernetes = {
    config_path    = pathexpand(var.kubeconfig_path)
    config_context = var.kube_context
  }
}

resource "helm_release" "keda" {
  name             = "keda"
  repository       = "https://kedacore.github.io/charts"
  chart            = "keda"
  version          = var.keda_chart_version
  namespace        = "keda"
  create_namespace = true
  wait             = true
  timeout          = 600
}
