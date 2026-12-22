namespace TicketFlow.Api.Data;

/// <summary>
/// The <c>ai</c> schema: the tables that the AI service reads or writes, through the group role that
/// <c>scripts/setup-ai.sql</c> creates. The migrations grant that role exactly what AD-03 lists, and nothing
/// in <c>public</c>.
/// </summary>
public static class AiSchema
{
    public const string Name = "ai";

    /// <summary>The group role of the AI service's login roles. It cannot log in.</summary>
    public const string AccessRole = "ticketflow_ai_access";

    /// <summary>The size of nomic-embed-text's vectors (AD-10).</summary>
    public const int EmbeddingDimensions = 768;

    public const string EmbeddingColumnType = "vector(768)";
}
