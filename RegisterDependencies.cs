using Aha.Feature.Event.Services;
using Microsoft.Extensions.DependencyInjection;
using Sitecore.DependencyInjection;

namespace Aha.Feature.Event
{
    public class RegisterDependencies : IServicesConfigurator
    {
        public void Configure(IServiceCollection serviceCollection)
        {
            serviceCollection.AddSingleton<IHivebriteSettingsProvider, HivebriteSettingsProvider>();
            // Singleton: the token is cached on the instance.
            serviceCollection.AddSingleton<IHivebriteTokenClient, HivebriteTokenClient>();
        }
    }
}