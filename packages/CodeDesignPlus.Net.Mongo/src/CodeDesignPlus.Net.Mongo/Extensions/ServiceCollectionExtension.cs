using System.Security.Authentication;
using CodeDesignPlus.Net.Core.Abstractions.Snapshots;
using CodeDesignPlus.Net.Core.Abstractions.Outbox;
using CodeDesignPlus.Net.Mongo.Outbox;
using CodeDesignPlus.Net.Mongo.Snapshots;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CodeDesignPlus.Net.Mongo.Extensions;

/// <summary>
/// Provides extension methods for adding and configuring MongoDB services.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds MongoDB services to the specified IServiceCollection.
    /// </summary>
    /// <typeparam name="TStartup">The type of the startup class.</typeparam>
    /// <param name="services">The IServiceCollection to add the services to.</param>
    /// <param name="configuration">The configuration being bound.</param>
    /// <returns>The IServiceCollection so that additional calls can be chained.</returns>
    /// <exception cref="ArgumentNullException">Thrown when services or configuration is null.</exception>
    /// <exception cref="Exceptions.MongoException">Thrown when the MongoOptions section is missing.</exception>
    public static IServiceCollection AddMongo<TStartup>(this IServiceCollection services, IConfiguration configuration) where TStartup : IStartup
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(MongoOptions.Section);

        if (!section.Exists())
            throw new Exceptions.MongoException($"The section {MongoOptions.Section} is required.");

        var options = section.Get<MongoOptions>();

        services
            .AddOptions<MongoOptions>()
            .Bind(section)
            .ValidateDataAnnotations();

        if(!options.Enable)
            return services;

        services.AddSingleton<IMongoClient>((serviceProvider) =>
        {
            var mongoOptions = serviceProvider.GetRequiredService<IOptions<MongoOptions>>().Value;

            MongoSerializerRegistration.RegisterSerializers();

            var mongoUrl = MongoUrl.Create(mongoOptions.ConnectionString);

            var clientSettings = MongoClientSettings.FromUrl(mongoUrl);

            clientSettings.SslSettings = new SslSettings
            {
                EnabledSslProtocols = mongoOptions.SslProtocols
            };

            // El driver traza por su cuenta (fuente MongoDB.Driver); Mongo:Diagnostic decide si lo hace y si el span lleva
            // el comando (Kappali pendings/748).
            clientSettings.TracingOptions = (mongoOptions.Diagnostic ?? new MongoDiagnosticOptions()).ToTracingOptions();

            var mongoClient = new MongoClient(clientSettings);

            return mongoClient;
        });

        // Donde las copias locales recuerdan si ya recibieron la foto completa de su fuente (CodeDesignPlus.Net.PubSub).
        services.TryAddSingleton<IProjectionSyncStore, MongoProjectionSyncStore>();

        // La bandeja de salida de los eventos: CodeDesignPlus.Net.PubSub encola aquí lo que publica y lo envía su
        // despachador (pendings/245).
        services.TryAddSingleton<IOutboxStore, MongoOutboxStore>();

        if (options.RegisterAutomaticRepositories)
            services.AddRepositories<TStartup>();

        if (options.RegisterHealthCheck)
            services
                .AddHealthChecks()
                .AddMongoDb(x =>
                {
                    var mongoClient = x.GetRequiredService<IMongoClient>();

                    return mongoClient;
                }, name: "MongoDB", tags: ["ready"]);

        return services;
    }

    /// <summary>
    /// Adds repositories to the specified IServiceCollection.
    /// </summary>
    /// <typeparam name="TStartup">The type of the startup class.</typeparam>
    /// <param name="services">The IServiceCollection to add the repositories to.</param>
    /// <exception cref="ArgumentNullException">Thrown when services is null.</exception>
    public static void AddRepositories<TStartup>(this IServiceCollection services) where TStartup : IStartup
    {
        var types = typeof(TStartup).Assembly.GetTypes();

        var repositories = types.Where(x => !x.IsNested && !x.IsInterface && typeof(IRepositoryBase).IsAssignableFrom(x));

        foreach (var repository in repositories)
        {
            var @interface = repository.GetInterfaces().FirstOrDefault(x => x.Name == $"I{repository.Name}");

            Exceptions.MongoException.ThrowIfNull(@interface, $"The interface I{repository.Name} is required.");

            services.AddSingleton(@interface, repository);
        }
    }
}