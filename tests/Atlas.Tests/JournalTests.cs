using Atlas.Storage;
using Atlas.Infrastructure;

namespace Atlas.Tests;

public sealed class JournalTests
{
    [Fact]
    public void DistinguishesInterruptedAndVerifiedOperations()
    {
        using var fx = new Fixture();
        var state = new LocalState(fx.State);
        var db = new AtlasDatabase(state);
        var a = new OperationRecord(Guid.NewGuid().ToString("N"), 1, Units.Now, "full", fx.Destination, "running");
        var b = a with { Key = Guid.NewGuid().ToString("N"), Type = "incremental", Status = "verified" };
        db.Record(a);
        db.Record(b);
        var next = new AtlasDatabase(state);
        Assert.Equal(1, next.RecoverInterrupted());
        Assert.Equal("interrupted", next.Operation(a.Key)?.Status);
        Assert.Equal(b, Assert.Single(next.HistoryOf(1, ["incremental"])));
        Assert.Throws<InvalidOperationException>(() => next.Record(b with { Location = fx.Home }));
    }
}
