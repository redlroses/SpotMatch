using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Npgsql;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Boards;

public sealed class BoardService(BoardsDbContext db, TimeProvider timeProvider, HybridCache cache)
{
    public async Task<Result<BoardDetailDto>> CreateAsync(
        long telegramId,
        CreateBoardRequest request,
        CancellationToken ct)
    {
        var validationError = ValidateMatchRule(request.MatchRule, request.MinMatchCount);
        if (validationError is not null)
        {
            return validationError;
        }

        var now = timeProvider.GetUtcNow();
        if (request.ExpiresAt is not null && request.ExpiresAt <= now)
        {
            return Error.Validation("boards.invalid_expiry", "Expiration time must be in the future.");
        }

        var category = string.IsNullOrWhiteSpace(request.Category) ? "General" : request.Category.Trim();

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var board = new Board
            {
                Id = Guid.CreateVersion7(),
                Name = request.Name.Trim(),
                Description = request.Description?.Trim(),
                Category = category,
                MatchRule = request.MatchRule,
                MinMatchCount = request.MatchRule == MatchRule.Threshold ? request.MinMatchCount : null,
                ExpiresAt = request.ExpiresAt,
                InviteCode = InviteCodeGenerator.Generate(),
                RequireApproval = request.RequireApproval,
                IconUrl = request.IconUrl?.Trim(),
                IsArchived = false,
                CreatedBy = telegramId,
                CreatedAt = now,
                UpdatedAt = now,
                Members =
                [
                    new BoardMember
                    {
                        TelegramId = telegramId,
                        Role = BoardRole.Admin,
                        JoinedAt = now
                    }
                ]
            };

            db.Boards.Add(board);

            try
            {
                await db.SaveChangesAsync(ct);
                return ToDetailDto(board);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                db.ChangeTracker.Clear();
            }
        }

        return Error.Conflict("boards.invite_collision", "Failed to generate a unique invite code. Please retry.");
    }

    public async Task<IReadOnlyList<BoardSummaryDto>> GetUserBoardsAsync(long telegramId, CancellationToken ct) =>
        await db.Boards
            .AsNoTracking()
            .Where(b => b.Members.Any(m => m.TelegramId == telegramId))
            .OrderByDescending(b => b.UpdatedAt)
            .Select(b => new BoardSummaryDto(
                b.Id,
                b.Name,
                b.Category,
                b.MatchRule,
                b.ExpiresAt,
                b.IsArchived,
                b.Members.Where(m => m.TelegramId == telegramId).Select(m => m.Role).First(),
                b.Members.Count,
                b.IconUrl))
            .ToListAsync(ct);

    public async Task<Result<BoardDetailDto>> GetByIdAsync(Guid boardId, long telegramId, CancellationToken ct)
    {
        var board = await db.Boards
            .AsNoTracking()
            .Include(b => b.Members)
            .SingleOrDefaultAsync(b => b.Id == boardId, ct);

        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        if (board.Members.All(m => m.TelegramId != telegramId))
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        return ToDetailDto(board);
    }

    public async Task<Result<BoardDetailDto>> UpdateAsync(
        Guid boardId,
        long telegramId,
        UpdateBoardRequest request,
        CancellationToken ct)
    {
        var validationError = ValidateMatchRule(request.MatchRule, request.MinMatchCount);
        if (validationError is not null)
        {
            return validationError;
        }

        var board = await db.Boards
            .Include(b => b.Members)
            .SingleOrDefaultAsync(b => b.Id == boardId, ct);

        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        var member = board.Members.SingleOrDefault(m => m.TelegramId == telegramId);
        if (member is null)
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        if (member.Role != BoardRole.Admin)
        {
            return Error.Forbidden("boards.admin_required", "Only board admins can update settings.");
        }

        var now = timeProvider.GetUtcNow();
        if (IsInactive(board, now))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot be modified.");
        }

        db.Entry(board).Property(x => x.Version).OriginalValue = request.Version;

        board.Name = request.Name.Trim();
        board.Description = request.Description?.Trim();
        board.Category = string.IsNullOrWhiteSpace(request.Category) ? "General" : request.Category.Trim();
        board.MatchRule = request.MatchRule;
        board.MinMatchCount = request.MatchRule == MatchRule.Threshold ? request.MinMatchCount : null;
        board.ExpiresAt = request.ExpiresAt;
        board.RequireApproval = request.RequireApproval;
        board.IconUrl = request.IconUrl?.Trim();
        board.IsArchived = request.IsArchived;
        board.UpdatedAt = now;

        await db.SaveChangesAsync(ct);
        await cache.RemoveByTagAsync($"board:{boardId}", ct);
        return ToDetailDto(board);
    }

    public async Task<Result<BoardDetailDto>> JoinByInviteCodeAsync(
        long telegramId,
        string rawInviteCode,
        CancellationToken ct)
    {
        var normalized = rawInviteCode.Trim().ToUpperInvariant();
        var board = await db.Boards
            .Include(b => b.Members)
            .SingleOrDefaultAsync(b => b.InviteCode == normalized, ct);

        if (board is null)
        {
            return Error.NotFound("boards.invalid_invite", "Invite code not found.");
        }

        var now = timeProvider.GetUtcNow();
        if (IsInactive(board, now))
        {
            return Error.Conflict("boards.inactive", "This board is archived or expired.");
        }

        if (board.Members.All(m => m.TelegramId != telegramId))
        {
            board.Members.Add(new BoardMember
            {
                BoardId = board.Id,
                TelegramId = telegramId,
                Role = BoardRole.Member,
                JoinedAt = now
            });
            board.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            await cache.RemoveByTagAsync($"board:{board.Id}", ct);
        }

        return ToDetailDto(board);
    }

    public async Task<Result<RotateInviteCodeResponse>> RotateInviteCodeAsync(
        Guid boardId,
        long telegramId,
        CancellationToken ct)
    {
        var board = await db.Boards
            .Include(b => b.Members)
            .SingleOrDefaultAsync(b => b.Id == boardId, ct);

        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        var member = board.Members.SingleOrDefault(m => m.TelegramId == telegramId);
        if (member is null)
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        if (member.Role != BoardRole.Admin)
        {
            return Error.Forbidden("boards.admin_required", "Only board admins can rotate the invite code.");
        }

        var now = timeProvider.GetUtcNow();
        if (IsInactive(board, now))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot be modified.");
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            board.InviteCode = InviteCodeGenerator.Generate();
            board.UpdatedAt = now;

            try
            {
                await db.SaveChangesAsync(ct);
                await cache.RemoveByTagAsync($"board:{boardId}", ct);
                return new RotateInviteCodeResponse(board.InviteCode, board.Version);
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
            }
        }

        return Error.Conflict("boards.invite_collision", "Failed to rotate invite code. Please retry.");
    }

    public async Task<Result<bool>> UpdateMemberRoleAsync(
        Guid boardId,
        long actorTelegramId,
        long targetTelegramId,
        BoardRole newRole,
        CancellationToken ct)
    {
        var board = await db.Boards
            .Include(b => b.Members)
            .SingleOrDefaultAsync(b => b.Id == boardId, ct);

        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        var actor = board.Members.SingleOrDefault(m => m.TelegramId == actorTelegramId);
        if (actor is null)
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        if (actor.Role != BoardRole.Admin)
        {
            return Error.Forbidden("boards.admin_required", "Only board admins can change roles.");
        }

        var now = timeProvider.GetUtcNow();
        if (IsInactive(board, now))
        {
            return Error.Conflict("boards.inactive", "Archived or expired boards cannot be modified.");
        }

        var target = board.Members.SingleOrDefault(m => m.TelegramId == targetTelegramId);
        if (target is null)
        {
            return Error.NotFound("boards.member_not_found", "Member not found on this board.");
        }

        if (target.Role == BoardRole.Admin &&
            newRole == BoardRole.Member &&
            board.Members.Count(m => m.Role == BoardRole.Admin) == 1 &&
            board.Members.Count > 1)
        {
            return Error.Conflict("boards.last_admin", "Cannot demote the last admin while other members remain.");
        }

        target.Role = newRole;
        board.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await cache.RemoveByTagAsync($"board:{boardId}", ct);

        return true;
    }

    public async Task<Result<bool>> LeaveBoardAsync(Guid boardId, long telegramId, CancellationToken ct)
    {
        var board = await db.Boards
            .Include(b => b.Members)
            .SingleOrDefaultAsync(b => b.Id == boardId, ct);

        if (board is null)
        {
            return Error.NotFound("boards.not_found", "Board not found.");
        }

        var member = board.Members.SingleOrDefault(m => m.TelegramId == telegramId);
        if (member is null)
        {
            return Error.Forbidden("boards.not_member", "You are not a member of this board.");
        }

        if (member.Role == BoardRole.Admin &&
            board.Members.Count(m => m.Role == BoardRole.Admin) == 1 &&
            board.Members.Count > 1)
        {
            return Error.Conflict("boards.last_admin", "Promote another admin before leaving the board.");
        }

        var now = timeProvider.GetUtcNow();
        board.Members.Remove(member);
        if (board.Members.Count == 0)
        {
            board.IsArchived = true;
        }

        board.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        await cache.RemoveByTagAsync($"board:{boardId}", ct);

        return true;
    }

    private static Error? ValidateMatchRule(MatchRule rule, int? minMatchCount)
    {
        if (rule == MatchRule.Threshold && (minMatchCount is null || minMatchCount < 2))
        {
            return Error.Validation("boards.invalid_threshold", "Threshold match rule requires minMatchCount >= 2.");
        }

        if (rule != MatchRule.Threshold && minMatchCount is not null)
        {
            return Error.Validation("boards.unexpected_threshold", "minMatchCount is only valid with Threshold match rule.");
        }

        return null;
    }

    private static bool IsInactive(Board board, DateTimeOffset now) =>
        board.IsArchived || (board.ExpiresAt is not null && board.ExpiresAt <= now);

    private static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    private static BoardDetailDto ToDetailDto(Board board) =>
        new(
            board.Id,
            board.Name,
            board.Description,
            board.Category,
            board.MatchRule,
            board.MinMatchCount,
            board.ExpiresAt,
            board.InviteCode,
            board.RequireApproval,
            board.IconUrl,
            board.IsArchived,
            board.CreatedBy,
            board.CreatedAt,
            board.UpdatedAt,
            board.Version,
            board.Members
                .OrderByDescending(m => m.Role)
                .ThenBy(m => m.JoinedAt)
                .Select(m => new BoardMemberDto(m.TelegramId, m.Role, m.JoinedAt))
                .ToList());
}
