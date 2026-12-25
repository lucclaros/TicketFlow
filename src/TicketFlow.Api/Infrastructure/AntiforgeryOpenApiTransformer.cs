using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace TicketFlow.Api.Infrastructure;

/// <summary>Documents the antiforgery header on every write operation.</summary>
public sealed class AntiforgeryOpenApiTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.Description.HttpMethod is "POST" or "PUT" or "PATCH" or "DELETE"
            && !context.Description.ActionDescriptor.EndpointMetadata.OfType<IgnoreAntiforgeryTokenAttribute>().Any())
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = SecuritySetup.AntiforgeryHeader,
                In = ParameterLocation.Header,
                Required = true,
                Description = "Token returned by GET /api/auth/antiforgery along with the account it belongs to. "
                    + "Request a new one after signing in or out.",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
            });
        }

        return Task.CompletedTask;
    }
}
