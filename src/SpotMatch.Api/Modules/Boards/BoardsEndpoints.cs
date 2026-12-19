using System.Security.Claims;
using SpotMatch.Api.Common;

namespace SpotMatch.Api.Modules.Boards;

/// <summary>
/// HTTP endpoints for collaborative board management, invites, and membership roles.
/// </summary>
public static class BoardsEndpoints
{
    public static IEndpointRouteBuilder MapBoardsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/boards").WithTags("Boards").RequireAuthorization();

        group.MapGet("/", GetBoardsAsync)
            .WithName("GetUserBoards")
            .WithSummary("Lists boards the authenticated user belongs to")
            .Produces<IReadOnlyList<BoardSummaryDto>>();

        group.MapPost("/", CreateBoardAsync)
            .WithName("CreateBoard")
            .WithSummary("Creates a new board and assigns the creator as admin")
            .Produces<BoardDetailDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest);

        group.MapGet("/{boardId:guid}", GetBoardByIdAsync)
            .WithName("GetBoardById")
            .WithSummary("Returns detailed board info for a member")
            .Produces<BoardDetailDto>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPatch("/{boardId:guid}", UpdateBoardAsync)
            .WithName("UpdateBoard")
            .WithSummary("Updates board settings with optimistic concurrency check")
            .Produces<BoardDetailDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/join", JoinBoardAsync)
            .RequireRateLimiting("join-board")
            .WithName("JoinBoard")
            .WithSummary("Joins a board using an invite code")
            .Produces<BoardDetailDto>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/{boardId:guid}/invite-code/rotate", RotateInviteCodeAsync)
            .WithName("RotateInviteCode")
            .WithSummary("Rotates the board invite code (admin only)")
            .Produces<RotateInviteCodeResponse>()
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPatch("/{boardId:guid}/members/{telegramId:long}/role", UpdateMemberRoleAsync)
            .WithName("UpdateBoardMemberRole")
            .WithSummary("Promotes or demotes a board member (admin only)")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{boardId:guid}/members/me", LeaveBoardAsync)
            .WithName("LeaveBoard")
            .WithSummary("Removes the current user from the board")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{boardId:guid}/members/{telegramId:long}", RemoveMemberAsync)
            .WithName("RemoveBoardMember")
            .WithSummary("Removes a member from the board and cleans up their votes (admin only)")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{boardId:guid}/icon", UploadBoardIconAsync)
            .DisableAntiforgery()
            .WithName("UploadBoardIcon")
            .WithSummary("Compresses and uploads a custom icon for the board (admin only)")
            .Produces<BoardIconUploadDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{boardId:guid}/icon", DeleteBoardIconAsync)
            .WithName("DeleteBoardIcon")
            .WithSummary("Removes the custom icon from the board (admin only)")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{boardId:guid}", DeleteBoardAsync)
            .WithName("DeleteBoard")
            .WithSummary("Deletes a board and asynchronously cleans up its spots, votes, matches, and media")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<IResult> GetBoardsAsync(
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetUserBoardsAsync(principal.GetTelegramId(), ct));

    private static async Task<IResult> CreateBoardAsync(
        CreateBoardRequest request,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct)
    {
        var result = await service.CreateAsync(principal.GetTelegramId(), request, ct);
        return result.ToHttpResult(board => TypedResults.Created($"/api/boards/{board.Id}", board));
    }

    private static async Task<IResult> GetBoardByIdAsync(
        Guid boardId,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.GetByIdAsync(boardId, principal.GetTelegramId(), ct)).ToHttpResult();

    private static async Task<IResult> UpdateBoardAsync(
        Guid boardId,
        UpdateBoardRequest request,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.UpdateAsync(boardId, principal.GetTelegramId(), request, ct)).ToHttpResult();

    private static async Task<IResult> JoinBoardAsync(
        JoinBoardRequest request,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.JoinByInviteCodeAsync(principal.GetTelegramId(), request.InviteCode, ct)).ToHttpResult();

    private static async Task<IResult> RotateInviteCodeAsync(
        Guid boardId,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.RotateInviteCodeAsync(boardId, principal.GetTelegramId(), ct)).ToHttpResult();

    private static async Task<IResult> UpdateMemberRoleAsync(
        Guid boardId,
        long telegramId,
        UpdateMemberRoleRequest request,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.UpdateMemberRoleAsync(boardId, principal.GetTelegramId(), telegramId, request.Role, ct))
            .ToHttpResult(_ => TypedResults.NoContent());

    private static async Task<IResult> LeaveBoardAsync(
        Guid boardId,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.LeaveBoardAsync(boardId, principal.GetTelegramId(), ct))
            .ToHttpResult(_ => TypedResults.NoContent());

    private static async Task<IResult> RemoveMemberAsync(
        Guid boardId,
        long telegramId,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.RemoveMemberAsync(boardId, principal.GetTelegramId(), telegramId, ct))
            .ToHttpResult(_ => TypedResults.NoContent());

    private static async Task<IResult> UploadBoardIconAsync(
        Guid boardId,
        IFormFile file,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct)
    {
        if (file.Length == 0 || file.Length > 5_242_880)
        {
            return Error.Validation("media.invalid_size", "Icon file size must be between 1 byte and 5 MB.")
                .ToProblemResult();
        }

        await using var ms = new MemoryStream((int)file.Length);
        await file.CopyToAsync(ms, ct);

        return (await service.UploadIconAsync(boardId, principal.GetTelegramId(), ms.ToArray(), ct))
            .ToHttpResult();
    }

    private static async Task<IResult> DeleteBoardIconAsync(
        Guid boardId,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.DeleteIconAsync(boardId, principal.GetTelegramId(), ct))
            .ToHttpResult(_ => TypedResults.NoContent());

    private static async Task<IResult> DeleteBoardAsync(
        Guid boardId,
        ClaimsPrincipal principal,
        BoardService service,
        CancellationToken ct) =>
        (await service.DeleteBoardAsync(boardId, principal.GetTelegramId(), ct))
            .ToHttpResult(_ => TypedResults.NoContent());
}
