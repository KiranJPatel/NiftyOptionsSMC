using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NiftyOptionsSMC.Application.Abstractions;

namespace NiftyOptionsSMC.Infrastructure.Alerting;

public static class AlertingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the §9 alerting pipeline: the SignalR hub/channel (always on — it's free,
    /// no external config needed), the Telegram channel (silently inert until a bot
    /// token/chat id are configured), <see cref="AlertDispatcher"/>, and the in-process
    /// <see cref="IDashboardUpdateNotifier"/> the Blazor dashboard subscribes to.
    /// </summary>
    public static IServiceCollection AddAlerting(
        this IServiceCollection services,
        Action<AlertThresholds>? configureThresholds = null,
        Action<TelegramAlertChannelOptions>? configureTelegram = null)
    {
        var thresholds = new AlertThresholds();
        configureThresholds?.Invoke(thresholds);
        thresholds.Validate();
        services.AddSingleton(thresholds);

        var telegramOptions = new TelegramAlertChannelOptions();
        configureTelegram?.Invoke(telegramOptions);
        services.AddSingleton(telegramOptions);

        services.AddSignalR();
        services.AddSingleton<IAlertChannel, SignalRAlertChannel>();

        services.AddHttpClient<TelegramWebhookAlertChannel>();
        services.AddSingleton<IAlertChannel>(sp => sp.GetRequiredService<TelegramWebhookAlertChannel>());

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<AlertDispatcher>();
        services.AddSingleton<IDashboardUpdateNotifier, DashboardUpdateNotifier>();

        return services;
    }
}
