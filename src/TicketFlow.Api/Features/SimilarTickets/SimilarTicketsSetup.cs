namespace TicketFlow.Api.Features.SimilarTickets;

public static class SimilarTicketsSetup
{
    public static IServiceCollection AddSimilarTickets(this IServiceCollection services)
    {
        services.AddOptions<TicketEmbeddingOptions>()
            .BindConfiguration(TicketEmbeddingOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<TicketEmbeddingQueue>();
        services.AddHostedService<TicketEmbedder>();
        return services;
    }
}
