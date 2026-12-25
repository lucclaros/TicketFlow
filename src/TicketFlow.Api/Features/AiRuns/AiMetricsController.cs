using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TicketFlow.Api.Data;
using TicketFlow.Api.Features.Tickets;
using TicketFlow.Domain;

namespace TicketFlow.Api.Features.AiRuns;

public sealed record AiKindMetricsResponse(
    [property: JsonConverter(typeof(EnumNameConverter<AiRunKind>))] AiRunKind Kind,
    // Queued or running.
    int Unfinished,
    int Succeeded,
    int Failed,
    // From the moment the run was sent to its end, of the runs that succeeded. Null without any.
    double? P50Ms,
    double? P95Ms);

/// <summary>Every proposal is in one of the counts, by what approving it now would find.</summary>
public sealed record AiProposalMetricsResponse(int Pending, int Executed, int Rejected, int Stale, int Expired);

/// <summary>The calls include the failed ones. The cost is in US dollars.</summary>
public sealed record AiModelMetricsResponse(
    string Provider, string Model, int Calls, int FailedCalls, long InputTokens, long OutputTokens, decimal Cost);

public sealed record AiMetricsResponse(
    // The runs created from here on.
    DateTimeOffset Since,
    // Every kind, zeros included.
    AiKindMetricsResponse[] Kinds,
    // The answer runs that succeeded and found no answer backed by the sources.
    int Abstained,
    AiProposalMetricsResponse Proposals,
    AiModelMetricsResponse[] Models,
    // Runs that called the fake provider, which is for tests: their times and tokens say nothing about a model.
    int SimulatedRuns);

[ApiController]
[Authorize(Roles = Roles.SupportAgent + "," + Roles.Administrator)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AiMetricsController(AppDbContext database, TimeProvider clock) : ControllerBase
{
    public const int Days = 30;

    private const string FakeProvider = "fake";

    /// <summary>
    /// Adds up everyone's runs of the last 30 days, other people's questions too: numbers only, and no text of
    /// anybody.
    /// </summary>
    [HttpGet("api/ai/metrics")]
    [ProducesResponseType<AiMetricsResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<AiMetricsResponse> Get(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var since = now.AddDays(-Days);
        var runs = database.AiRuns.Where(r => r.CreatedAt >= since && r.CreatedAt <= now);

        var counts = await runs
            .GroupBy(r => new { r.Kind, r.Status })
            .Select(group => new { group.Key.Kind, group.Key.Status, Count = group.Count() })
            .ToArrayAsync(cancellationToken);

        // LINQ has no percentiles.
        var succeeded = (int)AiRunStatus.Succeeded;
        var latencies = await database.Database.SqlQuery<KindLatency>(
            $"""
            SELECT "Kind",
                percentile_cont(0.5) WITHIN GROUP (ORDER BY "Ms") AS "P50Ms",
                percentile_cont(0.95) WITHIN GROUP (ORDER BY "Ms") AS "P95Ms"
            FROM (
                SELECT "Kind", (extract(epoch FROM "FinishedAt" - "StartedAt") * 1000)::double precision AS "Ms"
                FROM "AiRuns"
                WHERE "Status" = {succeeded} AND "CreatedAt" >= {since} AND "CreatedAt" <= {now}
            ) AS run
            GROUP BY "Kind"
            """).ToDictionaryAsync(l => l.Kind, cancellationToken);

        var abstained = await runs.CountAsync(
            r => r.Kind == AiRunKind.Answer && r.Status == AiRunStatus.Succeeded
                && EF.Functions.JsonContains(r.Result!, """{"answerable":false}"""),
            cancellationToken);

        var stored = await (
            from proposal in database.ActionProposals
            join run in runs on proposal.RunId equals run.Id
            join ticket in database.Tickets on run.TicketId equals ticket.Id
            select new { proposal.Status, proposal.ExpiresAt, TicketVersion = ticket.Version, ReadVersion = run.TicketVersion })
            .ToArrayAsync(cancellationToken);
        var proposals = stored.CountBy(
            p => ProposalReader.StatusNow(p.Status, p.ExpiresAt, p.TicketVersion, p.ReadVersion, now)).ToDictionary();

        var calls = database.LlmCalls.Where(c => runs.Any(r => r.Id == c.RunId));
        var models = await calls
            .GroupBy(c => new { c.Provider, c.Model })
            .Select(group => new AiModelMetricsResponse(
                group.Key.Provider,
                group.Key.Model,
                group.Count(),
                group.Count(c => c.ErrorCode != null),
                group.Sum(c => (long)c.InputTokens),
                group.Sum(c => (long)c.OutputTokens),
                group.Sum(c => c.Cost)))
            .ToArrayAsync(cancellationToken);

        var simulated = await calls
            .Where(c => c.Provider == FakeProvider)
            .Select(c => c.RunId)
            .Distinct()
            .CountAsync(cancellationToken);

        int Count(AiRunKind kind, params AiRunStatus[] statuses) =>
            counts.Where(c => c.Kind == kind && statuses.Contains(c.Status)).Sum(c => c.Count);

        return new AiMetricsResponse(
            since,
            [
                .. Enum.GetValues<AiRunKind>().Select(kind => new AiKindMetricsResponse(
                    kind,
                    Count(kind, AiRunStatus.Queued, AiRunStatus.Running),
                    Count(kind, AiRunStatus.Succeeded),
                    Count(kind, AiRunStatus.Failed),
                    latencies.GetValueOrDefault((int)kind)?.P50Ms,
                    latencies.GetValueOrDefault((int)kind)?.P95Ms)),
            ],
            abstained,
            new AiProposalMetricsResponse(
                proposals.GetValueOrDefault(ActionProposalStatus.Pending),
                proposals.GetValueOrDefault(ActionProposalStatus.Executed),
                proposals.GetValueOrDefault(ActionProposalStatus.Rejected),
                proposals.GetValueOrDefault(ActionProposalStatus.Stale),
                proposals.GetValueOrDefault(ActionProposalStatus.Expired)),
            [.. models.OrderByDescending(m => m.Calls).ThenBy(m => m.Model, StringComparer.Ordinal)],
            simulated);
    }

    private sealed record KindLatency(int Kind, double P50Ms, double P95Ms);
}
