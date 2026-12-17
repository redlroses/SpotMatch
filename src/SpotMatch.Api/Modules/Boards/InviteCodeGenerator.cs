using System.Security.Cryptography;

namespace SpotMatch.Api.Modules.Boards;

public static class InviteCodeGenerator
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTVWXYZ23456789";

    public static string Generate(int length = 8) =>
        RandomNumberGenerator.GetString(Alphabet, length);
}
