using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace TicketFlow.Api.Features.AiRuns;

/// <summary>What the API knows of the AI service, as the health endpoint reports it.</summary>
public enum AiServiceState
{
    NotConfigured,
    Available,

    /// <summary>The service answers, but refuses the service key.</summary>
    Rejected,
    Unavailable,
}

/// <summary>A call to the AI service failed. The code becomes the run's error code.</summary>
public sealed class AiServiceException(string code, string message, Exception? innerException = null)
    : Exception(message, innerException)
{
    public string Code { get; } = code;
}

/// <summary>What <c>POST /v1/runs</c> receives. The AI service's contract uses camelCase names.
/// An analyze run has a ticket and the categories to choose from; an answer run has a question. A triage run also
/// has the tools that its person's role may use, and who can work on tickets. The audiences are what the run may
/// read in the knowledge base (AD-04).</summary>
public sealed record AiServiceRunRequest(
    Guid RunId,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? TicketId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Question,
    string[] Audiences,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Categories,
    double TimeLimitSeconds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AiServiceAssignee[]? Assignees = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? Tools = null);

/// <summary>Someone a ticket can be assigned to. No name: the model only needs to know how busy they are.</summary>
public sealed record AiServiceAssignee(Guid Id, int OpenTickets, bool StartedRun);

/// <summary>What <c>POST /v1/runs</c> answers once the run is over, whether it succeeded or failed.</summary>
public sealed record AiServiceRunAnswer(
    string? Status,
    JsonElement? Result,
    string? ErrorCode,
    AiServiceStep[]? Steps,
    AiServiceLlmCall[]? LlmCalls,
    // Only for runs that propose actions: the version of the ticket they read, and the actions.
    uint? TicketVersion = null,
    AiServiceProposal?[]? Proposals = null);

/// <summary>An action to propose. The AI service fills the ticket in, never the model (R-001-1).</summary>
public sealed record AiServiceProposal(string? Kind, Guid TicketId, JsonElement? Payload, string? Rationale);

public sealed record AiServiceStep(string? Kind, string? Name, string? Summary, double DurationMs);

public sealed record AiServiceLlmCall(
    string? Provider,
    string? Model,
    string? Purpose,
    int InputTokens,
    int OutputTokens,
    double LatencyMs,
    int Attempts,
    decimal Cost,
    // The code of the error of a call that failed.
    string? Error = null);

/// <summary>What <c>POST /v1/retrieval/search</c> receives: the API decides the audiences (AD-04).</summary>
public sealed record AiServiceSearchRequest(string Query, string[] Audiences, int TopK);

public sealed record AiServiceSearchAnswer(string? Model, AiServicePassage[]? Results);

public sealed record AiServicePassage(
    Guid ChunkId, Guid DocumentId, string? Heading, int? Page, string? Text, double Similarity);

/// <summary>What <c>POST /v1/embeddings</c> answers.</summary>
public sealed record AiServiceEmbeddingAnswer(string? Model, float[]? Embedding);

/// <summary>
/// Calls the AI service with the service key (AD-02). A run's delegated token travels in its own header,
/// <c>X-Run-Token</c>, never in the one that carries the key.
/// </summary>
public sealed class AiServiceClient(HttpClient http, IOptions<AiServiceOptions> options)
{
    public const string RunTokenHeader = "X-Run-Token";
    public const string RequestIdHeader = "X-Request-ID";

    /// <summary>A run's answer is small: a result, a trace and the model calls. Anything bigger is refused.</summary>
    public const int MaxAnswerBytes = 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Asks <c>GET /v1/ping</c>, which answers only to a valid key.</summary>
    public async Task<AiServiceState> PingAsync(CancellationToken cancellationToken)
    {
        if (!options.Value.IsConfigured)
        {
            return AiServiceState.NotConfigured;
        }

        try
        {
            using var request = NewRequest(HttpMethod.Get, "v1/ping");
            using var response = await http.SendAsync(request, cancellationToken);

            return response.StatusCode switch
            {
                HttpStatusCode.OK => AiServiceState.Available,
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => AiServiceState.Rejected,
                _ => AiServiceState.Unavailable,
            };
        }
        catch (HttpRequestException)
        {
            return AiServiceState.Unavailable;
        }
    }

    /// <summary>Sends a run and waits for its outcome. Runs are not retried: a run may cost money.</summary>
    public async Task<AiServiceRunAnswer> RunAsync(
        AiServiceRunRequest run, string runToken, CancellationToken cancellationToken)
    {
        using var request = NewRequest(HttpMethod.Post, "v1/runs");
        request.Headers.Add(RunTokenHeader, runToken);

        // The AI service logs the run under its ID.
        request.Headers.Add(RequestIdHeader, run.RunId.ToString());
        request.Content = JsonContent.Create(run, options: Json);

        return await SendAsync<AiServiceRunAnswer>(request, "The AI service's answer is not a run.", cancellationToken);
    }

    /// <summary>Searches the knowledge base, within the audiences of the request only.</summary>
    public async Task<AiServiceSearchAnswer> SearchAsync(
        AiServiceSearchRequest search, CancellationToken cancellationToken)
    {
        if (!options.Value.IsConfigured)
        {
            throw new AiServiceException(AiRunErrors.NotConfigured, "The AI service is not configured.");
        }

        using var request = NewRequest(HttpMethod.Post, "v1/retrieval/search");
        request.Content = JsonContent.Create(search, options: Json);

        return await SendAsync<AiServiceSearchAnswer>(
            request, "The AI service's answer is not a search result.", cancellationToken);
    }

    /// <summary>The embedding of a ticket's text, to compare with those of other tickets.</summary>
    public async Task<AiServiceEmbeddingAnswer> EmbedAsync(string text, CancellationToken cancellationToken)
    {
        using var request = NewRequest(HttpMethod.Post, "v1/embeddings");
        request.Content = JsonContent.Create(new { text }, options: Json);

        return await SendAsync<AiServiceEmbeddingAnswer>(
            request, "The AI service's answer is not an embedding.", cancellationToken);
    }

    private async Task<T> SendAsync<T>(
        HttpRequestMessage request, string invalidAnswer, CancellationToken cancellationToken)
        where T : class
    {
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException error) when (error.HttpRequestError is HttpRequestError.ConnectionError
            or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError
            or HttpRequestError.ProxyTunnelError)
        {
            throw new AiServiceException(AiRunErrors.Unavailable, "The AI service could not be reached.", error);
        }
        catch (HttpRequestException error)
        {
            // Among others, an answer over MaxAnswerBytes.
            throw new AiServiceException(AiRunErrors.InvalidAnswer, "The AI service's answer could not be read.", error);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                    break;
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    throw new AiServiceException(AiRunErrors.Rejected, $"The AI service answered {status}.");
                case HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout:
                    throw new AiServiceException(AiRunErrors.Unavailable, $"The AI service answered {status}.");
                default:
                    throw new AiServiceException(AiRunErrors.InvalidAnswer, $"The AI service answered {status}.");
            }

            try
            {
                return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
                    ?? throw new JsonException("The answer is null.");
            }
            catch (JsonException error)
            {
                throw new AiServiceException(AiRunErrors.InvalidAnswer, invalidAnswer, error);
            }
        }
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ServiceKey);
        return request;
    }
}
