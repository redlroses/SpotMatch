namespace SpotMatch.Api.Modules.Boards;

public sealed class BoardMember
{
    public Guid BoardId { get; set; }
    public long TelegramId { get; set; }
    public BoardRole Role { get; set; } = BoardRole.Member;
    public DateTimeOffset JoinedAt { get; set; }
}
