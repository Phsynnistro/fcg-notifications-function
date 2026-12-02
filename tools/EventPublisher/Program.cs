// Publica UserCreatedEvent e PaymentProcessedEvent exatamente como UsersAPI e PaymentsAPI fazem
// (MassTransit 8.5.10 + JsonStringEnumConverter). Dois usos:
//
//   1) Demo/teste de carga:  dotnet run --project tools/EventPublisher -- 50
//      => publica 50 pares de eventos; ótimo para mostrar o KEDA escalando de 0 a N no vídeo.
//   2) Atualizar fixtures:   CAPTURE_DIR=tests/Fcg.Notifications.Function.UnitTests/Fixtures dotnet run --project tools/EventPublisher
//      => liga filas temporárias aos exchanges, publica 1 par e grava o corpo REAL recebido do broker.
//
// Variáveis: RABBITMQ_HOST (localhost), RABBITMQ_USER (fcg), RABBITMQ_PASS (fcg_dev_pwd).
using System.Diagnostics;
using System.Text;
using System.Text.Json.Serialization;
using Fcg.Contracts.Events;
using MassTransit;
using RabbitMQ.Client;

var host = Environment.GetEnvironmentVariable("RABBITMQ_HOST") ?? "localhost";
var user = Environment.GetEnvironmentVariable("RABBITMQ_USER") ?? "fcg";
var pass = Environment.GetEnvironmentVariable("RABBITMQ_PASS") ?? "fcg_dev_pwd";
var captureDir = Environment.GetEnvironmentVariable("CAPTURE_DIR");
var count = args.Length > 0 && int.TryParse(args[0], out var n) ? n : 1;

// Um listener faz o MassTransit criar Activities e, portanto, gravar o traceparent nas mensagens.
using var listener = new ActivityListener
{
    ShouldListenTo = _ => true,
    Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded
};
ActivitySource.AddActivityListener(listener);

string[] exchanges = ["fcg.user-created", "fcg.payment-processed"];
IConnection? connection = null;
IChannel? channel = null;
if (captureDir is not null)
{
    connection = await new ConnectionFactory { HostName = host, UserName = user, Password = pass }.CreateConnectionAsync();
    channel = await connection.CreateChannelAsync();
    foreach (var exchange in exchanges)
    {
        await channel.ExchangeDeclareAsync(exchange, ExchangeType.Fanout, durable: true);
        await channel.QueueDeclareAsync($"capture.{exchange}", durable: false, exclusive: false, autoDelete: true);
        await channel.QueueBindAsync($"capture.{exchange}", exchange, "");
    }
}

var bus = Bus.Factory.CreateUsingRabbitMq(cfg =>
{
    cfg.Host(host, "/", h => { h.Username(user); h.Password(pass); });
    cfg.ConfigureJsonSerializerOptions(json => { json.Converters.Add(new JsonStringEnumConverter()); return json; });
    // Nos serviços reais isto vem do [EntityName] nos contratos. A cópia do contrato na função não tem o
    // atributo (não referencia MassTransit), então o nome do exchange é definido aqui. Sem isso, o MassTransit
    // publicaria em "Fcg.Contracts.Events:UserCreatedEvent" e a fila da função nunca receberia nada.
    cfg.Message<UserCreatedEvent>(m => m.SetEntityName("fcg.user-created"));
    cfg.Message<PaymentProcessedEvent>(m => m.SetEntityName("fcg.payment-processed"));
});
await bus.StartAsync();

using var source = new ActivitySource("EventPublisher");
for (var i = 0; i < count; i++)
{
    using var activity = source.StartActivity("demo publish");
    var userId = Guid.NewGuid();
    await bus.Publish(new UserCreatedEvent(userId, "Ana Souza", "ana@exemplo.com", DateTime.UtcNow));
    await bus.Publish(new PaymentProcessedEvent(Guid.NewGuid(), userId, Guid.NewGuid(), 1234.5m,
        i % 5 == 4 ? PaymentStatus.Rejected : PaymentStatus.Approved, i % 5 == 4 ? "Cartão recusado" : null,
        "ana@exemplo.com", "Hollow Quest", DateTime.UtcNow));
}
Console.WriteLine($"Publicados {count} UserCreatedEvent e {count} PaymentProcessedEvent em {host}.");
await bus.StopAsync();

if (channel is not null)
{
    await Task.Delay(1000);
    Directory.CreateDirectory(captureDir!);
    foreach (var exchange in exchanges)
    {
        var result = await channel.BasicGetAsync($"capture.{exchange}", autoAck: true)
            ?? throw new InvalidOperationException($"Nada capturado de {exchange}.");
        var file = Path.Combine(captureDir!, $"{exchange["fcg.".Length..]}.masstransit.json");
        await File.WriteAllTextAsync(file, Encoding.UTF8.GetString(result.Body.Span));
        Console.WriteLine($"Fixture gravada: {file}");
    }
    await channel.DisposeAsync();
    await connection!.DisposeAsync();
}
