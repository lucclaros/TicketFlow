namespace TicketFlow.Api.Features.AccessTokens;

/// <summary>What an access token may read. Every scope is read-only: tokens never change data (AD-02).</summary>
public static class AccessTokenScopes
{
    public const string TicketsRead = "tickets:read";

    public const string KnowledgeBaseRead = "kb:read";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        TicketsRead,
        KnowledgeBaseRead,
    };
}

/// <summary>
/// Lets requests authenticated by an access token with this scope reach a <c>GET</c> endpoint. Without
/// it, an endpoint refuses access tokens.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class AccessTokenScopeAttribute(string scope) : Attribute
{
    public string Scope { get; } = scope;
}
