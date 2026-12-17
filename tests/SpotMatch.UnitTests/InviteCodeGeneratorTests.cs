using SpotMatch.Api.Modules.Boards;

namespace SpotMatch.UnitTests;

public sealed class InviteCodeGeneratorTests
{
    private const string AllowedAlphabet = "ABCDEFGHJKMNPQRSTVWXYZ23456789";

    [Fact]
    public void Generate_ShouldProduceUppercaseCrockfordBase32CodeOfRequestedLength()
    {
        var code = InviteCodeGenerator.Generate();

        Assert.Equal(8, code.Length);
        Assert.All(code, ch => Assert.Contains(ch, AllowedAlphabet));
    }

    [Fact]
    public void Generate_ShouldProduceDistinctCodesAcrossCalls()
    {
        var codes = Enumerable.Range(0, 100)
            .Select(_ => InviteCodeGenerator.Generate())
            .ToHashSet(StringComparer.Ordinal);

        Assert.Equal(100, codes.Count);
    }
}
