using System.Security.Claims;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Voting;

/// <summary>
/// HTTP endpoints for double-blind swipes, matches, and consensus ranking.
/// </summary>
public static class VotingEndpoints
{
    public static IEndpointRouteBuilder MapVotingEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/boards/{boardId:guid}")
            .WithTags("Voting")
            .RequireAuthorization();

        group.MapPost("/votes", CastVoteAsync)
            .WithName("CastVote")
            .WithSummary("Casts or updates a user's vote on an approved spot and evaluates board match rules")
            .Produces<VoteResultDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/matches", GetMatchesAsync)
            .WithName("GetBoardMatches")
            .WithSummary("Lists matched spots for the board ordered by match time descending")
            .Produces<IReadOnlyList<MatchDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/consensus", GetConsensusAsync)
            .WithName("GetBoardConsensus")
            .WithSummary("Returns double-blind consensus rankings for spots voted by the user or already matched")
            .Produces<IReadOnlyList<ConsensusSpotDto>>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> CastVoteAsync(
        Guid boardId,
        CastVoteRequest request,
        ClaimsPrincipal principal,
        VotingService service,
        CancellationToken ct) =>
        (await service.CastVoteAsync(boardId, principal.GetTelegramId(), request, ct)).ToHttpResult();

    private static async Task<IResult> GetMatchesAsync(
        Guid boardId,
        ClaimsPrincipal principal,
        VotingService service,
        CancellationToken ct) =>
        (await service.GetMatchesAsync(boardId, principal.GetTelegramId(), ct)).ToHttpResult();

    private static async Task<IResult> GetConsensusAsync(
        Guid boardId,
        ClaimsPrincipal principal,
        VotingService service,
        CancellationToken ct) =>
        (await service.GetConsensusAsync(boardId, principal.GetTelegramId(), ct)).ToHttpResult();
}
