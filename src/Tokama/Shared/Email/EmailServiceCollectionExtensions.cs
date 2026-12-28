using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tokama.Shared.SafeHttp;

namespace Tokama.Shared.Email;

public static class EmailServiceCollectionExtensions
{
    /// <summary>Registers <see cref="IEmailSender"/> and <see cref="MailAccounts"/>. Safe to call more than once.</summary>
    public static IServiceCollection AddEmail(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(IEmailSender)))
        {
            return services;
        }

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IDnsResolver, SystemDnsResolver>();
        services.TryAddSingleton(new MailTestOptions());
        services.AddSingleton<MailServerConnector>();
        services.AddScoped<MailAccounts>();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        return services;
    }
}
