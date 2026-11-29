using System.Text.Json.Serialization;
using MassTransit;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FactoryPulse.ServiceDefaults;

public static class ServiceDefaultsExtensions
{
    /// <summary>Health checks + enums serialized as strings in the REST API.</summary>
    public static IHostApplicationBuilder AddFactoryDefaults(this IHostApplicationBuilder builder)
    {
        builder.Services.AddHealthChecks();
        builder.Services.ConfigureHttpJsonOptions(options =>
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        return builder;
    }

    public static WebApplication MapFactoryDefaults(this WebApplication app)
    {
        app.MapHealthChecks("/healthz");
        return app;
    }

    /// <summary>
    /// Registers MassTransit on RabbitMQ. Consumers are added by the caller; every consumer gets
    /// its own queue (kebab-case name) unless the caller binds it to an explicit endpoint.
    /// </summary>
    public static IServiceCollection AddFactoryMessaging(this IServiceCollection services,
                                                         IConfiguration configuration,
                                                         Action<IBusRegistrationConfigurator>? configureConsumers = null,
                                                         Action<IBusRegistrationContext, IRabbitMqBusFactoryConfigurator>? configureBus = null)
    {
        services.AddMassTransit(x =>
        {
            x.SetKebabCaseEndpointNameFormatter();
            configureConsumers?.Invoke(x);

            x.UsingRabbitMq((context, cfg) =>
            {
                var rabbit = configuration.GetSection("RabbitMq");
                cfg.Host(rabbit["Host"] ?? "localhost", rabbit["VirtualHost"] ?? "/", h =>
                {
                    h.Username(rabbit["Username"] ?? throw new InvalidOperationException("RabbitMq:Username is not configured"));
                    h.Password(rabbit["Password"] ?? throw new InvalidOperationException("RabbitMq:Password is not configured"));
                });

                cfg.UseMessageRetry(r => r.Interval(3, TimeSpan.FromSeconds(2)));
                configureBus?.Invoke(context, cfg);
                cfg.ConfigureEndpoints(context);
            });
        });

        return services;
    }

    /// <summary>
    /// Creates the service's database on first start. SQL Server needs ~20s to boot in a container,
    /// so keep retrying instead of crashing.
    /// </summary>
    public static async Task EnsureDatabaseAsync<TContext>(this WebApplication app)
        where TContext : DbContext
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Database");
        const int maxAttempts = 40;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var scope = app.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<TContext>();
                await db.Database.EnsureCreatedAsync();
                logger.LogInformation("Database for {Context} is ready", typeof(TContext).Name);
                return;
            }
            catch (Exception ex) when (attempt < maxAttempts)
            {
                logger.LogWarning("Database not ready (attempt {Attempt}/{Max}): {Message}", attempt, maxAttempts, ex.Message);
                await Task.Delay(TimeSpan.FromSeconds(3));
            }
        }
    }
}
