# FCG — Notifications Function (serverless)

Função serverless de **notificações** da FIAP Cloud Games. Substitui a `NotificationsAPI` da Fase 2: em vez de um
container ligado 24/7 esperando eventos, uma **Azure Function (.NET 10, isolated worker)** é **acionada direto pelas
filas do RabbitMQ** e o **KEDA** mantém **zero réplicas** enquanto as filas estão vazias.

> Parte da arquitetura da FIAP Cloud Games. Visão geral e ADRs no repositório
> [fcg-orchestration](https://github.com/Phsynnistro/fcg-orchestration). Decisão desta migração: [ADR-0015](docs/adr/0015-notificacoes-como-funcao-serverless.md).

**Stack:** .NET 10 · Azure Functions v4 (isolated) · gatilho RabbitMQ · KEDA · Terraform · OpenTelemetry · xUnit

---

## 1. O problema e a resposta em uma frase

O enunciado: *"o serviço de notificações passa a maior parte do tempo ocioso [...] manter um container rodando 24/7
para uma tarefa tão esporádica está se provando um desperdício"*.

A resposta: **o custo passa a acompanhar a demanda.** Sem mensagem na fila, não existe processo rodando. Chegou
mensagem, o KEDA sobe a função; a fila cresceu, ele sobe mais réplicas; esvaziou, volta a zero.

```
                     ANTES (Fase 2)                                    DEPOIS (Fase 3)

 UsersAPI ─▶ [fcg.user-created] ─▶ notifications.user-created     UsersAPI ─▶ [fcg.user-created] ─▶ notifications-fn.user-created ─┐
                                          │                                                                 │ (DLQ: *.dlq)    │
 PaymentsAPI ─▶ [fcg.payment-processed] ─┬┴▶ NotificationsAPI    PaymentsAPI ─▶ [fcg.payment-processed] ─┬─▶ notifications-fn.payment-processed
                                         │   (2 pods, 24/7,                                              │            │
                                         │    HPA mínimo 2)                                              │            ▼  KEDA lê o tamanho das filas
                                         └▶ catalog.payment-processed                                    │   0 pods ⇄ N pods de notifications-function
                                                                                                         └─▶ catalog.payment-processed (inalterado)
```

## 2. Por que Azure Functions + KEDA (e não Lambda)

Resumo da [ADR-0015](docs/adr/0015-notificacoes-como-funcao-serverless.md). O ponto decisivo é **onde está o broker**:
o RabbitMQ roda **dentro do seu Kind**. Uma função na nuvem (Lambda ou Function App) não alcança esse broker sem expô-lo
na internet ou migrá-lo para um serviço gerenciado.

| | Azure Functions + KEDA (escolhida) | Lambda + Amazon MQ | Functions + Service Bus |
|---|---|---|---|
| Gatilho direto da fila | ✔ RabbitMQ | ✔ RabbitMQ | ✔ Service Bus |
| Escala a zero | ✔ | ✔ | ✔ |
| Publicadores mudam? | Não | Só a URL do broker | **Sim**, trocar transporte do MassTransit |
| Custo para o TC | Zero | Broker pago, mesmo ocioso | Baixo, mas reescreve 3 serviços |

**O contra-argumento honesto:** com KEDA, "serverless" está no **modelo de programação** (você escreve só a função,
o runtime cuida de conexão, ack e escala) e na **escala a zero**, não no faturamento: o cluster continua seu.
Se a banca exigir "nuvem", a mesma imagem roda no Azure Container Apps (que usa KEDA por baixo) sem mudar código.

## 3. Como funciona por dentro

### 3.1 Host e worker (modelo isolated)

```
┌──────────────── pod notifications-function ────────────────┐
│  Functions HOST (imagem oficial)        WORKER (.NET 10)   │
│  ├─ extensão RabbitMQ: conecta,  gRPC   ├─ Program.cs (DI)  │
│  │  consome, ack/reject       ◀──────▶  ├─ Functions/*      │
│  └─ log no stdout                       └─ Application/*    │
└────────────────────────────────────────────────────────────┘
```

Quem fala com o RabbitMQ é o **host**. O seu código (worker) é um processo .NET normal, com `Program.cs` e injeção de
dependência, que recebe a mensagem já entregue. O modelo **in-process** perde suporte em 10/11/2026, por isso não é opção.

### 3.2 Camadas (mesma ideia da Fase 2, Clean/Hexagonal)

| Pasta | Papel | Depende de Azure Functions? |
|---|---|---|
| `Functions/` | **Adapter de entrada.** Recebe `byte[]` da fila, chama o caso de uso. Fino de propósito | Sim |
| `Infrastructure/Messaging/` | **Anti-corruption layer** do envelope MassTransit | Não |
| `Application/` | Caso de uso (`NotificationService`), templates, porta `IEmailSender` | Não |
| `Infrastructure/Email/` | Adapter de saída: "envia" o e-mail no log (requisito do desafio) | Não |
| `Contracts/Events/` | Cópia dos contratos, **mesmo namespace** dos publicadores | Não |

Os templates e a regra "só compra aprovada gera e-mail" vieram da Fase 2 sem alteração. Só a borda mudou: era um
`IConsumer<T>` do MassTransit, agora é um método com `[RabbitMQTrigger]`.

### 3.3 O envelope do MassTransit (a pegadinha principal)

Os publicadores continuam com MassTransit, que **não** publica o evento "cru". Mensagem real capturada do broker
(em [`Fixtures/`](tests/Fcg.Notifications.Function.UnitTests/Fixtures)):

```json
{
  "messageId": "4b000000-...",
  "messageType": [ "urn:message:Fcg.Contracts.Events:PaymentProcessedEvent" ],
  "message": { "orderId": "...", "price": "1234.5", "status": "Approved", ... },
  "headers": { "MT-Activity-Id": "00-187d8e59...-53d24e19...-01" }
}
```

Três consequências tratadas no `MassTransitEnvelopeReader`:

1. O evento está em `message`, não na raiz.
2. **`decimal` vem como string** (`"1234.5"`). Desserializar sem `AllowReadingFromString` quebra o `PaymentProcessedEvent`.
3. `messageType` identifica o contrato por **namespace + nome**. Por isso o namespace `Fcg.Contracts.Events` é mantido
   e um teste de contrato quebra se alguém "arrumar" o nome.

### 3.4 Ack, retry e DLQ

| Resultado da função | O que a extensão faz | Onde a mensagem termina |
|---|---|---|
| Retorna normalmente | `ack` | Removida da fila |
| Lança exceção | Republica com header `requeueCount + 1` | Volta para a fila |
| Lança exceção e passou do limite | `reject` sem requeue | **DLQ** (`*.dlq`) via `x-dead-letter-*` |

Testado com uma mensagem inválida: 6 execuções com falha e a mensagem chegou à `notifications-fn.user-created.dlq`
com o histórico em `x-death`. Por isso as Functions **não** têm `try/catch`: engolir a exceção daria `ack` numa
mensagem que falhou, ou seja, e-mail perdido sem rastro.

### 3.5 Escala com KEDA

O `ScaledObject` tem um gatilho `rabbitmq` por fila, no modo `QueueLength`:

- `activationValue: 0`: qualquer mensagem pronta tira a função do zero.
- `value: 5`: alvo de 5 mensagens por réplica (fila com 23 ⇒ 5 réplicas, limitado por `max_replicas`).
- `cooldownPeriod: 60`: 60 s de filas vazias e volta a 0.

O KEDA cria e gerencia um HPA; por isso o Terraform cria o Deployment com 0 réplicas e **ignora** esse campo depois.

### 3.6 Tracing distribuído

O MassTransit grava o contexto W3C no envelope (`headers."MT-Activity-Id"`). A função abre um span `CONSUMER` com
esse contexto como pai. Resultado, verificado no Jaeger: o span `notifications-fn.payment-processed process` tem o
**mesmo trace id** da publicação, então aparece dentro do trace da "Compra de Jogo".

## 4. Estrutura

```
src/Fcg.Notifications.Function/
├── Functions/                      UserCreatedFunction, PaymentProcessedFunction (gatilhos)
├── Application/                    NotificationService, EmailTemplates, IEmailSender
├── Infrastructure/Messaging/       MassTransitEnvelopeReader (anti-corruption layer)
├── Infrastructure/Email/           ConsoleEmailSender
├── Infrastructure/Observability/   OpenTelemetry (traces) e spans da função
├── Contracts/                      eventos (namespace Fcg.Contracts.Events) e MessageUrn
├── Program.cs · host.json · local.settings.json.example
tests/Fcg.Notifications.Function.UnitTests/   18 testes, incluindo mensagens reais capturadas
tools/EventPublisher/               publica eventos como UsersAPI/PaymentsAPI (demo de carga e fixtures)
infra/terraform/00-keda/            KEDA via Helm (uma vez por cluster)
infra/terraform/10-function/        filas, DLQs, bindings, Secret, ConfigMap, Deployment, ScaledObject
scripts/deploy-kind.sh              build → kind load → terraform (00 e 10)
scripts/rabbitmq-topology.sh        mesmas filas/DLQs/bindings via API HTTP (usado pelo docker compose do orquestrador)
docs/adr/0015-...md                 a decisão e seus trade-offs
Dockerfile                          SDK 10 → imagem oficial do Functions; usuário não-root, porta 8080
```

## 5. Executar

### 5.1 Pré-requisitos

Ambiente do `fcg-orchestration` no ar (Kind `fcg`, namespace `fcg`, RabbitMQ e Jaeger), mais Docker, kind, kubectl e
Terraform ≥ 1.9. Para rodar sem cluster, basta Docker.

### 5.2 Local, sem Kubernetes (o jeito mais rápido de ver funcionando)

```bash
# RabbitMQ local + filas pelo próprio Terraform (só a parte do broker)
docker run -d --name rabbitmq -p 5672:5672 -p 15672:15672 \
  -e RABBITMQ_DEFAULT_USER=fcg -e RABBITMQ_DEFAULT_PASS=fcg_dev_pwd rabbitmq:4-management
cd infra/terraform/10-function && terraform init
TF_VAR_rabbitmq_password=fcg_dev_pwd terraform apply -target=rabbitmq_binding.main
cd ../../..

# a função
docker build -t fcg/notifications-function:1.0.0 .
docker run --rm --network host \
  -e RabbitMqConnection=amqp://fcg:fcg_dev_pwd@localhost:5672/ \
  -e UserCreatedQueueName=notifications-fn.user-created \
  -e PaymentProcessedQueueName=notifications-fn.payment-processed \
  fcg/notifications-function:1.0.0

# em outro terminal: publica 5 pares de eventos como os serviços reais publicariam
dotnet run --project tools/EventPublisher -- 5
```

Com o Functions Core Tools instalado, dá para rodar sem Docker: copie `local.settings.json.example` para
`local.settings.json` e rode `func start` dentro de `src/Fcg.Notifications.Function`.

### 5.3 No Kind (o ambiente do vídeo)

```bash
TF_VAR_rabbitmq_password=fcg_dev_pwd ./scripts/deploy-kind.sh
```

O script roda os testes no build da imagem, carrega a imagem no Kind, aplica a stack `00-keda`, abre um port-forward
da API de gerenciamento do RabbitMQ (o provider do Terraform precisa dela) e aplica a stack `10-function`.

### 5.4 Migração (cutover) da NotificationsAPI da Fase 2

Depois que a função estiver no ar, remova o serviço antigo **e suas filas**. Sem isso, as filas `notifications.*`
continuam ligadas aos exchanges e acumulam mensagens para sempre, e o e-mail sai duas vezes enquanto os dois rodam.

```bash
kubectl -n fcg delete deploy,svc,hpa,configmap,secret -l app.kubernetes.io/name=notifications-api
kubectl -n fcg exec deploy/rabbitmq -- rabbitmqctl delete_queue notifications.user-created
kubectl -n fcg exec deploy/rabbitmq -- rabbitmqctl delete_queue notifications.payment-processed
```

No `fcg-orchestration`, remova também `k8s/50-notifications-api-*`, o serviço do `docker-compose.yml` e a entrada
de `notifications` nos scripts de build/deploy.

### 5.5 Roteiro de demonstração (vídeo, ~3 min)

```bash
kubectl -n fcg get deploy,hpa,scaledobject -l app.kubernetes.io/name=notifications-function -w   # terminal 1: 0/0
kubectl -n fcg port-forward svc/rabbitmq 5672:5672 &                                              # terminal 2
RABBITMQ_PASS=fcg_dev_pwd dotnet run --project tools/EventPublisher -- 50                        #   100 mensagens
kubectl -n fcg logs -l app.kubernetes.io/name=notifications-function -f --tail=50                 # terminal 3: e-mails
```

Mostre: réplicas subindo de **0 → N**, os e-mails no log, o trace no Jaeger com o span da função dentro da compra, e
depois de ~60 s as réplicas **voltando a 0**. Para a DLQ: publique uma mensagem inválida pelo painel do RabbitMQ
(Queues › `notifications-fn.user-created` › Publish message) e mostre ela chegando na `.dlq`.

## 6. Testes

```bash
dotnet test                       # 18 testes
docker build --target test .      # os mesmos testes dentro do build da imagem
```

| Teste | O que protege |
|---|---|
| `MassTransitEnvelopeReaderTests` | Leitura das mensagens **reais** do MassTransit (decimal como texto, enum como texto, traceparent) e rejeição de corpo inválido ou tipo errado |
| `NotificationServiceTests` | Regra de negócio: boas-vindas; confirmação só para pagamento aprovado |
| `EmailTemplatesTests` | Formatação de moeda em pt-BR sem ICU |
| `ContractTests` | Identidade dos contratos (`urn:message:Fcg.Contracts.Events:*`) |
| `NotificationsTelemetryTests` | O span da função continua o trace do publicador |

Para atualizar as fixtures com o formato atual do MassTransit:
`CAPTURE_DIR=tests/Fcg.Notifications.Function.UnitTests/Fixtures dotnet run --project tools/EventPublisher`.

## 7. Configuração

| Variável | Exemplo | Origem no K8s | Descrição |
|---|---|---|---|
| `RabbitMqConnection` | `amqp://fcg:••••@rabbitmq.fcg.svc.cluster.local:5672/` | **Secret** | URI usada pelo gatilho e pelo scaler do KEDA |
| `UserCreatedQueueName` | `notifications-fn.user-created` | ConfigMap | Fila do gatilho `UserCreated` |
| `PaymentProcessedQueueName` | `notifications-fn.payment-processed` | ConfigMap | Fila do gatilho `PaymentProcessed` |
| `Email__From` | `no-reply@fiapcloudgames.com` | ConfigMap | Remetente |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | `http://jaeger:4317` | ConfigMap | Coletor OTLP. Ausente ⇒ sem exportação de traces |
| `AzureWebJobsStorage` | *(vazio)* | ConfigMap | Não usado pelo gatilho RabbitMQ |

O `terraform.tfstate` guarda a senha do RabbitMQ **em texto puro**: está no `.gitignore` e nunca deve ser versionado.
Em time, use backend remoto com criptografia (Azure Storage, S3 + KMS).

## 8. Achados de engenharia (o que só apareceu testando de verdade)

Tudo abaixo foi encontrado rodando a função contra um RabbitMQ real com mensagens publicadas pelo MassTransit 8.5.10:

1. **Extensão RabbitMQ 2.x não funciona no host atual.** Com `Worker.Extensions.RabbitMQ` 2.0.4 e 2.1.0, o host
   (4.1055, imagem `4-dotnet-isolated10.0`) carrega a extensão mas falha ao indexar o gatilho
   (`Can't bind parameter 'body' to type 'System.String'`, idem `Byte[]`), e as duas funções ficam desabilitadas
   **sem derrubar o container**: o pod fica "saudável" e não consome nada. Fixado em **1.1.0**, que funciona.
   Lição: verifique no log a linha `Found the following functions` depois de qualquer upgrade.
2. **`UseFunctionsWorkerDefaults()` do pacote OpenTelemetry do worker "sumiu" com os logs.** Ele assume o pipeline de
   logs do worker; sem exportador de logs, os "e-mails" deixaram de aparecer no `kubectl logs`. Ligamos só traces.
3. **`decimal` serializado como string** pelo MassTransit (seção 3.3).
4. **Drift do Terraform em filas.** O RabbitMQ 4 devolve `x-queue-type: classic` mesmo quando não declarado; sem
   declará-lo, todo `plan` mandava **recriar a fila**, o que apaga as mensagens dela.
5. **Nome do exchange é contrato do publicador.** Sem `[EntityName]`, o MassTransit publicaria em
   `Fcg.Contracts.Events:UserCreatedEvent` e a fila da função nunca receberia nada (ver `tools/EventPublisher`).

## 9. Limitações e próximos passos

- **KEDA não foi executado no ambiente onde esta versão foi construída** (sem Kubernetes aninhado). A stack
  `10-function` passou em `terraform validate` e a parte do RabbitMQ foi aplicada de verdade e é idempotente;
  Deployment, `TriggerAuthentication` e `ScaledObject` precisam ser confirmados no seu Kind. A versão do chart do
  KEDA (`2.20.0`) também deve ser conferida com `helm search repo kedacore/keda --versions`.
- **Sem backoff exponencial nem kill switch** (regressão frente à ADR-0012): a reentrega da extensão é imediata.
  Com SMTP real, acrescentar retry com Polly no adapter de e-mail.
- **Sem inbox:** reentrega pode duplicar e-mail (mesmo trade-off da Fase 2).
- **Cold start:** a primeira mensagem após o ocioso espera o pod subir (alguns segundos).
- **Filas quorum** seriam a escolha durável recomendada no RabbitMQ 4; mantivemos `classic` por consistência com as
  filas que o MassTransit cria nos outros serviços.
