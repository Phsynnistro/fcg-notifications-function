namespace Fcg.Notifications.Function.UnitTests;

/// <summary>
/// Mensagens CAPTURADAS do RabbitMQ, publicadas pelo MassTransit 8.5.10 com a mesma configuração
/// dos serviços da Fase 2 (scripts/capture-envelope). Testar contra o formato real evita o erro clássico
/// de testar contra o JSON que a gente "acha" que o publicador manda.
/// </summary>
internal static class Fixture
{
    public static string Read(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));
}
