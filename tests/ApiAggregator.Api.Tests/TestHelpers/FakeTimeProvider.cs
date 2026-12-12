namespace ApiAggregator.Api.Tests.TestHelpers;

/// <summary>
/// Minimal manually-advanced <see cref="TimeProvider"/> for deterministic time-based tests
/// (e.g. cache TTL expiry). Only <see cref="GetUtcNow"/> is overridden, which is all the code
/// under test consumes.
/// </summary>
public sealed class FakeTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    public FakeTimeProvider(DateTimeOffset start) => _utcNow = start;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    /// <summary>Moves the clock forward by <paramref name="delta"/>.</summary>
    public void Advance(TimeSpan delta) => _utcNow += delta;
}
