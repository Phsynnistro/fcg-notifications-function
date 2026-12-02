using Fcg.Notifications.Function;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Hosting;

// Isolated worker: Program.cs normal, com DI e configuração do .NET. Quem fala com o RabbitMQ é o
// Functions HOST (extensão RabbitMQ); este processo só recebe a mensagem já entregue via gRPC.
var builder = FunctionsApplication.CreateBuilder(args);

builder.Services.AddNotifications(builder.Configuration);

builder.Build().Run();
