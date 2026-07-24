namespace NiftyOptionsSMC.Tests.TestFramework;

/// <summary>
/// Minimal controllable <see cref="TimeProvider"/> for deterministic cooldown/timeout tests.
/// <c>Microsoft.Extensions.TimeProvider.Testing</c>'s FakeTimeProvider would normally cover
/// this, but that's a separate NuGet package this build doesn't have access to (see
/// docs/BUILD-NOTES.md) — <see cref="TimeProvider"/> itself is a plain abstract BCL class
/// designed to be subclassed exactly like this, so the "test double" is only a few lines.
/// </summary>
public sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now += delta;
}
