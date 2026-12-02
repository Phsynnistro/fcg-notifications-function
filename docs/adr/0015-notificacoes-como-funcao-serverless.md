# ADR-0015 — NotificationsAPI vira função serverless (Azure Functions isolated + KEDA)

**Status.** Aceita em 02/12/2026.

**Contexto.** O enunciado da Fase 3 aponta que a NotificationsAPI "passa a maior parte do tempo ociosa" e exige
refatorá-la para FaaS (Lambda, Azure Functions ou Cloud Functions), **acionada diretamente por mensagens da fila**,
em repositório próprio com IaC. Restrições do nosso ambiente:

- O sistema roda num cluster **Kind local** (ADR-0013) com **RabbitMQ dentro do cluster**.
- Os publicadores (UsersAPI, PaymentsAPI) usam **MassTransit 8** e não devem mudar por causa desta migração.
- Custo de nuvem zero e demo reproduzível em vídeo.

**Opções avaliadas.**

| Opção | Gatilho direto da fila | Escala a zero | Mexe nos publicadores | Custo | Problema |
|---|---|---|---|---|---|
| **A. Azure Functions (isolated) + KEDA no cluster** | Sim (gatilho RabbitMQ) | Sim (KEDA) | Não | Zero | Você opera o cluster; "serverless" no modelo de programação e na escala, não no faturamento |
| B. AWS Lambda + Amazon MQ (RabbitMQ) | Sim (event source mapping) | Sim | Só a URL do broker | ~US$ 25+/mês | Broker sai do Kind; rede Kind→AWS; credenciais de nuvem no vídeo |
| C. Azure Functions Flex Consumption + Service Bus | Sim | Sim | **Sim** (trocar transporte do MassTransit) | Baixo | Reescreve a mensageria de 3 serviços para atender 1 requisito |
| D. Azure Functions na nuvem + gatilho RabbitMQ | Sim | **Não** (exige plano Premium/Elastic, ≥ 1 instância) | Não | ~US$ 150/mês | Contradiz o motivo da migração (recurso ocioso) e não alcança o RabbitMQ do Kind |

**Decisão.** Opção A. A função é um projeto **Azure Functions isolated worker (.NET 10)** com **gatilho RabbitMQ**,
empacotado na imagem oficial `azure-functions/dotnet-isolated:4-dotnet-isolated10.0` e executado no cluster com o
**KEDA** escalando de **0 a N** pelo tamanho das filas. IaC em **Terraform**, em duas stacks:
`00-keda` (plataforma, uma vez por cluster) e `10-function` (filas, DLQs, bindings, Deployment, ScaledObject).

**Detalhes que decorrem da decisão.**

1. **Topologia do broker vira IaC.** Antes o MassTransit criava fila e binding ao subir o consumer. Com escala a
   zero, a função pode não estar rodando quando o evento é publicado; sem fila prévia, o exchange fanout descartaria
   a mensagem. O Terraform cria as filas `notifications-fn.*`, as DLQs `*.dlq` e os bindings aos exchanges.
2. **Filas novas, não as antigas.** As filas `notifications.*` da Fase 2 não têm argumentos de DLQ e o RabbitMQ
   recusa redeclará-las com argumentos diferentes (`PRECONDITION_FAILED`).
3. **Envelope MassTransit.** O corpo é `application/vnd.masstransit+json`: o evento vem em `message`, com `messageType`
   e `headers` ao redor, e `decimal` serializado como texto. Um *anti-corruption layer* (`MassTransitEnvelopeReader`)
   valida o tipo e desserializa; testes usam mensagens **capturadas** do broker.
4. **Retry e DLQ.** A extensão reentrega a mensagem que falhou (header `requeueCount`) e, esgotadas as tentativas
   (6 execuções observadas), faz *reject* sem requeue; o RabbitMQ a move para a DLQ (`x-dead-letter-*`).
5. **Tracing.** O contexto W3C do publicador (`headers."MT-Activity-Id"` no envelope) vira pai do span da função:
   o e-mail aparece no mesmo trace da compra no Jaeger.

**Consequências.**

- ➕ Zero pods com filas vazias: atende literalmente o problema do enunciado. Escala horizontal automática por demanda.
- ➕ Publicadores intactos; CatalogAPI continua recebendo sua cópia de `PaymentProcessedEvent` (fan-out).
- ➕ Mesmo código e imagem rodam no Azure Container Apps ou num Function App Premium se um dia for para a nuvem.
- ➖ **Regressão de resiliência frente à ADR-0012:** a reentrega da extensão é imediata (sem backoff exponencial) e não
  há *kill switch*. Com o "e-mail" simulado por log isso não pesa; com SMTP real, acrescentar retry com backoff no
  adapter de e-mail (Polly) antes de ir para produção.
- ➖ **Cold start:** a primeira mensagem após um período ocioso espera o pod subir (KEDA polling 5 s + startup do
  host). Aceitável para e-mail transacional; inaceitável para algo síncrono.
- ➖ Sem inbox (igual à Fase 2, ADR-0003/0006): em reentrega, um e-mail pode sair duplicado.
- ➖ Extensão RabbitMQ fixada em **1.1.0**: as versões 2.x falham ao indexar o gatilho no host atual (ver README,
  "Achados"). Reavaliar a cada atualização da imagem base.
