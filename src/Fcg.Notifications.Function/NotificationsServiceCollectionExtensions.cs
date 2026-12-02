using Fcg.Notifications.Function.Application.Abstractions;
using Fcg.Notifications.Function.Application.Notifications;
using Fcg.Notifications.Function.Infrastructure.Email;
using Fcg.Notifications.Function.Infrastructure.Observability;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Fcg.Notifications.Function;

public static class NotificationsServiceCollectionExtensions
{
    public static IServiceCollection AddNotifications(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<EmailOptions>().Bind(configuration.GetSection(EmailOptions.SectionName));
        services.AddSingleton<IEmailSender, ConsoleEmailSender>();
        services.AddSingleton<NotificationService>();
        services.AddObservability(configuration);
        return services;
    }
}
