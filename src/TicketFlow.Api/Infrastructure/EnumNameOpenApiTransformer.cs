using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using TicketFlow.Api.Features.Tickets;

namespace TicketFlow.Api.Infrastructure;

/// <summary>Lists the accepted values of query parameters that are bound as text.</summary>
public sealed class EnumNameOpenApiTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        foreach (var described in context.Description.ParameterDescriptions)
        {
            var names = described.ModelMetadata?.ValidatorMetadata.OfType<EnumNameAttribute>()
                .FirstOrDefault()?.Names;
            var parameter = operation.Parameters?.FirstOrDefault(p => p.Name == described.Name);

            if (names is not null && parameter?.Schema is OpenApiSchema schema)
            {
                schema.Enum = [.. names.Select(name => (JsonNode)JsonValue.Create(name))];
            }
        }

        return Task.CompletedTask;
    }
}
