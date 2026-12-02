using Fcg.Contracts.Events;
using Fcg.Notifications.Function.Application.Notifications;

namespace Fcg.Notifications.Function.UnitTests;

public sealed class EmailTemplatesTests
{
    [Theory]
    [InlineData("1234.5", "R$ 1.234,50")]
    [InlineData("59.9", "R$ 59,90")]
    [InlineData("0", "R$ 0,00")]
    public void Confirmacao_FormataValorNoPadraoBrasileiro(string price, string expected)
    {
        var payment = new PaymentProcessedEvent(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            decimal.Parse(price, System.Globalization.CultureInfo.InvariantCulture), PaymentStatus.Approved, null,
            "ana@exemplo.com", "Hollow Quest", DateTime.UtcNow);

        Assert.Contains(expected, EmailTemplates.PurchaseConfirmation(payment).Body);
    }
}
