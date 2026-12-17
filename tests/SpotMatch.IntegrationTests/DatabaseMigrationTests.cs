using SpotMatch.Api.Common;

namespace SpotMatch.IntegrationTests;

[Collection("Integration")]
public sealed class DatabaseMigrationTests(IntegrationTestFixture fixture)
{
    [Fact]
    public async Task MigrateWithAdvisoryLock_ShouldSucceedUnderConcurrentCalls()
    {
        var tasks = Enumerable.Range(0, 3)
            .Select(_ => DatabaseMigrator.MigrateWithAdvisoryLockAsync(fixture.Factory.Services, CancellationToken.None));

        await Task.WhenAll(tasks);
    }
}
