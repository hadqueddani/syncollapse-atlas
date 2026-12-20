namespace Atlas.Analytics;

public readonly record struct Tile(double X, double Y, double Width, double Height);

/// <summary>Balanced recursive partition. Its area preserves logical byte share.</summary>
public static class Treemap
{
    public static Tile[] Layout(IReadOnlyList<long> weights, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width < 0 || height < 0 || weights.Any(x => x < 0))
            throw new ArgumentOutOfRangeException(nameof(weights));
        if (weights.Count > 512) throw new ArgumentException("Group small tiles first.");
        var output = new Tile[weights.Count];
        var values = weights.Select(v => (double)v).ToArray();
        void Split(int start, int end, Tile box)
        {
            int length = end - start;
            if (length == 0) return;
            double sum = 0;
            for (int i = start; i < end; i++) sum += values[i];
            if (sum <= 0) return;
            if (length == 1) { output[start] = box; return; }
            double left = values[start];
            int mid = start + 1;
            while (mid < end - 1 && Math.Abs(sum / 2 - left - values[mid]) < Math.Abs(sum / 2 - left)) left += values[mid++];
            double ratio = left / sum;
            if (box.Width >= box.Height)
            {
                var first = box.Width * ratio;
                Split(start, mid, box with { Width = first });
                Split(mid, end, new(box.X + first, box.Y, box.Width - first, box.Height));
            }
            else
            {
                var first = box.Height * ratio;
                Split(start, mid, box with { Height = first });
                Split(mid, end, new(box.X, box.Y + first, box.Width, box.Height - first));
            }
        }
        Split(0, values.Length, new(0, 0, width, height));
        return output;
    }
}
