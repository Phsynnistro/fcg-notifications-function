variable "kubeconfig_path" {
  description = "Caminho do kubeconfig."
  type        = string
  default     = "~/.kube/config"
}

variable "kube_context" {
  description = "Contexto do cluster. Kind criado com cluster/kind-config.yaml do fcg-orchestration => kind-fcg."
  type        = string
  default     = "kind-fcg"
}

variable "keda_chart_version" {
  description = "Versão do chart kedacore/keda (fixada: upgrade é decisão explícita). Confira com: helm search repo kedacore/keda --versions"
  type        = string
  default     = "2.20.0"
}
