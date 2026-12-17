using Microsoft.EntityFrameworkCore;
using SpotMatch.Api.Common;
using SpotMatch.Contracts.Events;
using SpotMatch.Media;
using Wolverine.EntityFrameworkCore;

namespace SpotMatch.Api.Modules.Voting;

public sealed class VotingService(
    IDbContextOutbox<VotingDbContext> outbox,
    IBoardReadService boardReadService,
    ISpotReadService spotReadService,
    IMediaStorage mediaStorage,
    TimeProvider timeProvider)
{
    public async Task<Result<VoteResultDto>> CastVoteAsync(
        Guid boardId,
        long telegramId,
        CastVoteRequest request,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.ContainsKey(telegramId))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        var now = timeProvider.GetUtcNow();
        if (!board.IsActive(now))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot accept votes.");
        }

        var spot = await spotReadService.GetSpotForVotingAsync(boardId, request.SpotId, ct);
        if (spot is null || !spot.IsApproved)
        {
            return Error.NotFound("spots.not_found", "Approved spot not found on this board.");
        }

        var db = outbox.DbContext;
        var voteId = Guid.CreateVersion7();
        var voteString = request.Vote.ToString().ToLowerInvariant();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO voting.votes (id, board_id, spot_id, telegram_id, vote, created_at, updated_at)
            VALUES ({voteId}, {boardId}, {request.SpotId}, {telegramId}, {voteString}, {now}, {now})
            ON CONFLICT (board_id, telegram_id, spot_id) DO UPDATE SET
                vote = EXCLUDED.vote,
                updated_at = EXCLUDED.updated_at;
            """,
            ct);

        var existingMatch = await db.Matches
            .AsNoTracking()
            .Where(m => m.BoardId == boardId && m.SpotId == request.SpotId)
            .Select(m => (DateTimeOffset?)m.MatchedAt)
            .SingleOrDefaultAsync(ct);

        if (existingMatch is not null)
        {
            return new VoteResultDto(boardId, request.SpotId, request.Vote, true, existingMatch);
        }

        if (request.Vote != VoteValue.Yes)
        {
            return new VoteResultDto(boardId, request.SpotId, request.Vote, false, null);
        }

        var yesCount = await db.Votes
            .AsNoTracking()
            .CountAsync(
                v => v.BoardId == boardId && v.SpotId == request.SpotId && v.VoteValue == VoteValue.Yes,
                ct);

        if (!MatchEvaluator.IsMatchReached(board.MatchRule, board.MinMatchCount, board.MemberCount, yesCount))
        {
            return new VoteResultDto(boardId, request.SpotId, request.Vote, false, null);
        }

        var inserted = await db.Database
            .SqlQuery<Guid>(
                $"""
                INSERT INTO voting.matches (board_id, spot_id, matched_votes_count, matched_at)
                VALUES ({boardId}, {request.SpotId}, {yesCount}, {now})
                ON CONFLICT (board_id, spot_id) DO NOTHING
                RETURNING board_id AS "Value";
                """)
            .ToListAsync(ct);

        if (inserted.Count > 0)
        {
            await outbox.PublishAsync(new MatchCreated(
                boardId,
                request.SpotId,
                spot.Title,
                yesCount,
                now));

            await outbox.SaveChangesAndFlushMessagesAsync(ct);
            return new VoteResultDto(boardId, request.SpotId, request.Vote, true, now);
        }

        var winnerMatchedAt = await db.Matches
            .AsNoTracking()
            .Where(m => m.BoardId == boardId && m.SpotId == request.SpotId)
            .Select(m => (DateTimeOffset?)m.MatchedAt)
            .SingleOrDefaultAsync(ct);

        return new VoteResultDto(boardId, request.SpotId, request.Vote, winnerMatchedAt is not null, winnerMatchedAt);
    }

    public async Task<Result<IReadOnlyList<MatchDto>>> GetMatchesAsync(
        Guid boardId,
        long telegramId,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.ContainsKey(telegramId))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        var db = outbox.DbContext;
        var matches = await db.Matches
            .AsNoTracking()
            .Where(m => m.BoardId == boardId)
            .OrderByDescending(m => m.MatchedAt)
            .ToListAsync(ct);

        if (matches.Count == 0)
        {
            return Array.Empty<MatchDto>();
        }

        var spotIds = matches.Select(m => m.SpotId).ToHashSet();
        var spots = await spotReadService.GetSpotsByIdsAsync(boardId, spotIds, ct);
        var countsBySpot = await LoadVoteCountsAsync(db, boardId, spotIds, ct);

        var result = matches.Select(m =>
        {
            var spot = spots.GetValueOrDefault(m.SpotId);
            var counts = countsBySpot.GetValueOrDefault(m.SpotId);
            var photoKeys = spot?.PhotoKeys ?? [];

            return new MatchDto(
                m.BoardId,
                m.SpotId,
                spot?.Title ?? "Unknown place",
                photoKeys.Select(mediaStorage.GetPublicUrl).ToArray(),
                photoKeys.Select(k => mediaStorage.GetPublicUrl(mediaStorage.GetThumbKey(k))).ToArray(),
                m.MatchedVotesCount,
                counts.Yes,
                counts.Maybe,
                counts.No,
                m.MatchedAt,
                spot?.Latitude,
                spot?.Longitude,
                spot?.SearchName);
        }).ToList();

        return result;
    }

    public async Task<Result<IReadOnlyList<ConsensusSpotDto>>> GetConsensusAsync(
        Guid boardId,
        long telegramId,
        CancellationToken ct)
    {
        var board = await boardReadService.GetBoardContextAsync(boardId, ct);
        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (!board.Members.ContainsKey(telegramId))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        var db = outbox.DbContext;

        var myVotes = await db.Votes
            .AsNoTracking()
            .Where(v => v.BoardId == boardId && v.TelegramId == telegramId)
            .ToDictionaryAsync(v => v.SpotId, v => v.VoteValue, ct);

        var matchedSpotIds = await db.Matches
            .AsNoTracking()
            .Where(m => m.BoardId == boardId)
            .Select(m => m.SpotId)
            .ToHashSetAsync(ct);

        var visibleSpotIds = myVotes.Keys.Concat(matchedSpotIds).ToHashSet();
        if (visibleSpotIds.Count == 0)
        {
            return Array.Empty<ConsensusSpotDto>();
        }

        var spots = await spotReadService.GetSpotsByIdsAsync(boardId, visibleSpotIds, ct);
        var countsBySpot = await LoadVoteCountsAsync(db, boardId, visibleSpotIds, ct);

        var items = visibleSpotIds
            .Where(spots.ContainsKey)
            .Select(spotId =>
            {
                var spot = spots[spotId];
                var counts = countsBySpot.GetValueOrDefault(spotId);
                var score = MatchEvaluator.CalculateConsensusScore(counts.Yes, counts.Maybe, counts.No);

                return new ConsensusSpotDto(
                    spotId,
                    spot.Title,
                    spot.PhotoKeys.Select(mediaStorage.GetPublicUrl).ToArray(),
                    spot.PhotoKeys.Select(k => mediaStorage.GetPublicUrl(mediaStorage.GetThumbKey(k))).ToArray(),
                    score,
                    counts.Yes,
                    counts.Maybe,
                    counts.No,
                    matchedSpotIds.Contains(spotId),
                    myVotes.TryGetValue(spotId, out var myVote) ? myVote : null);
            })
            .OrderByDescending(x => x.IsMatch)
            .ThenByDescending(x => x.Score)
            .ThenByDescending(x => x.YesCount)
            .ToList();

        return items;
    }

    private static async Task<Dictionary<Guid, (int Yes, int Maybe, int No)>> LoadVoteCountsAsync(
        VotingDbContext db,
        Guid boardId,
        IReadOnlyCollection<Guid> spotIds,
        CancellationToken ct)
    {
        var voteCounts = await db.Votes
            .AsNoTracking()
            .Where(v => v.BoardId == boardId && spotIds.Contains(v.SpotId))
            .GroupBy(v => new { v.SpotId, v.VoteValue })
            .Select(g => new { g.Key.SpotId, g.Key.VoteValue, Count = g.Count() })
            .ToListAsync(ct);

        return voteCounts
            .GroupBy(x => x.SpotId)
            .ToDictionary(
                g => g.Key,
                g => (
                    Yes: g.Where(i => i.VoteValue == VoteValue.Yes).Sum(i => i.Count),
                    Maybe: g.Where(i => i.VoteValue == VoteValue.Maybe).Sum(i => i.Count),
                    No: g.Where(i => i.VoteValue == VoteValue.No).Sum(i => i.Count)));
    }
}
