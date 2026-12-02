output "queues" {
  description = "Filas consumidas pela função e suas DLQs."
  value       = { for k, q in rabbitmq_queue.main : k => { queue = q.name, dlq = rabbitmq_queue.dlq[k].name } }
}

output "watch_scaling" {
  description = "Acompanhe o scale-to-zero ao vivo (bom para o vídeo)."
  value       = "kubectl -n ${var.namespace} get deploy,hpa,scaledobject -l app.kubernetes.io/name=${local.app_name} -w"
}

output "logs" {
  value = "kubectl -n ${var.namespace} logs -l app.kubernetes.io/name=${local.app_name} -f --tail=100"
}
