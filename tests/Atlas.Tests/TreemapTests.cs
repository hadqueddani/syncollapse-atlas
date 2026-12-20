using Atlas.Analytics;

namespace Atlas.Tests;

public sealed class TreemapTests
{
    [Fact]
    public void TilesPreserveAreaWithoutOverlap()
    {
        long[] sizes = [100_000_000_000, 75000004122, 35000000000, 100004, 6000, 1, 0];
        var tiles = Treemap.Layout(sizes, 900, 220);
        Assert.Equal(sizes.Length, tiles.Length);
        for (int i = 0; i < tiles.Length; i++)
        {
            var t = tiles[i];
            Assert.InRange(t.X + t.Width, 0, 900.00001);
            Assert.InRange(t.Y + t.Height, 0, 220.00001);
            Assert.Equal(sizes[i] / (double)sizes.Sum(), t.Width * t.Height / (900 * 220), 8);
            foreach (var other in tiles.Skip(i + 1))
                Assert.True(other.Width == 0 || other.Height == 0 || other.X >= t.X + t.Width - 1e-6 ||
                    other.Y >= t.Y + t.Height - 1e-6 || other.X + other.Width <= t.X + 1e-6 || other.Y + other.Height <= t.Y + 1e-6);
        }
    }

    [Fact]
    public void ZeroAndInvalidWeights()
    {
        Assert.All(Treemap.Layout([0,0], 200, 150), tile => Assert.Equal(default, tile));
        Assert.Throws<ArgumentOutOfRangeException>(() => Treemap.Layout([-1, 2], 200, 150));
    }
}
