namespace Sptb.Analytics.Tracking;

/// <summary>Optimal 1-D split of values into lines (the split that minimises the sum of squared distances to the line means; ties go to the earlier split). No roles are used.</summary>
internal static class LineClustering
{
    /// <summary>The mean of each line, ascending.</summary>
    /// <param name="sortedValues">The values, ascending.</param>
    /// <param name="lines">Number of lines wanted (fewer when there are fewer values).</param>
    /// <returns>The line means.</returns>
    internal static double[] LineMeans(IReadOnlyList<double> sortedValues, int lines)
    {
        var n = sortedValues.Count;
        var k = Math.Min(lines, n);
        if (k <= 0) return [];
        var s1 = new double[n + 1];
        var s2 = new double[n + 1];
        for (var i = 0; i < n; i++)
        {
            s1[i + 1] = s1[i] + sortedValues[i];
            s2[i + 1] = s2[i] + sortedValues[i] * sortedValues[i];
        }

        // cost of values i..j-1 (j exclusive) as one line
        double Cost(int i, int j)
        {
            var cnt = j - i;
            var sum = s1[j] - s1[i];
            return s2[j] - s2[i] - sum * sum / cnt;
        }

        var dp = new double[k + 1][];
        var from = new int[k + 1][];
        for (var c = 0; c <= k; c++)
        {
            dp[c] = new double[n + 1];
            from[c] = new int[n + 1];
            Array.Fill(dp[c], double.PositiveInfinity);
        }

        dp[0][0] = 0;
        for (var c = 1; c <= k; c++)
        {
            for (var j = c; j <= n; j++)
            {
                for (var i = c - 1; i < j; i++)
                {
                    if (double.IsPositiveInfinity(dp[c - 1][i])) continue;
                    var v = dp[c - 1][i] + Cost(i, j);
                    if (v < dp[c][j] - 1e-12)
                    {
                        dp[c][j] = v;
                        from[c][j] = i;
                    }
                }
            }
        }

        var means = new double[k];
        var end = n;
        for (var c = k; c >= 1; c--)
        {
            var start = from[c][end];
            means[c - 1] = (s1[end] - s1[start]) / (end - start);
            end = start;
        }

        return means;
    }
}
