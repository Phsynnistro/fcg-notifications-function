namespace Fcg.Contracts;

/// <summary>
/// Identidade de uma mensagem no "envelope" do MassTransit: <c>urn:message:{Namespace}:{Nome}</c>.
/// Derivada do próprio tipo para que renomear o contrato quebre os testes, e não a produção.
/// </summary>
public static class MessageUrn
{
    public static string For<T>() => For(typeof(T));

    public static string For(Type type) => $"urn:message:{type.Namespace}:{type.Name}";
}
