namespace AirQLive.Core.Research;

// Isolation Forest, Liu et al.: random recursive splits; short expected paths
// indicate unusual samples. No labels, thresholds or test rows enter fitting.
public sealed class IsolationForest
{
    public sealed record Node(int Size, int Feature = -1, double Split = 0, Node? Left = null, Node? Right = null);
    public List<Node> Trees { get; } = new();
    public int SampleSize { get; private set; }
    public int FeatureCount { get; private set; }
    private bool exactFeatureCount;
    public int Seed { get; } = 42;

    public static IsolationForest Restore(int sampleSize, List<Node> trees, int? featureCount = null)
    {
        if (sampleSize is < 2 or > 128 || trees is null || trees.Count != 100 || featureCount is <= 0)
            throw new InvalidDataException("Ungültiges gespeichertes Modell.");
        var maximumFeature = -1;
        var maximumDepth = (int)Math.Ceiling(Math.Log2(sampleSize));
        foreach (var tree in trees)
        {
            if (tree is null || tree.Size != sampleSize)
                throw new InvalidDataException("Ungültige Stichprobe im gespeicherten Modell.");
            Validate(tree, 0);
        }
        // Older snapshots did not store their complete input schema. A feature
        // that never appears in a split cannot be inferred from those trees.
        var forest = new IsolationForest { SampleSize = sampleSize,
            FeatureCount = featureCount ?? Math.Max(1, maximumFeature + 1), exactFeatureCount = featureCount.HasValue };
        forest.Trees.AddRange(trees);
        return forest;

        void Validate(Node node, int depth)
        {
            if (depth > maximumDepth || node.Size is < 1 || node.Size > sampleSize || !double.IsFinite(node.Split))
                throw new InvalidDataException("Ungültiger Baum im gespeicherten Modell.");
            if (node.Feature == -1)
            {
                if (node.Left is not null || node.Right is not null)
                    throw new InvalidDataException("Ungültiges Blatt im gespeicherten Modell.");
                return;
            }
            if (node.Feature < 0 || node.Feature == int.MaxValue || (featureCount.HasValue && node.Feature >= featureCount.Value) ||
                node.Left is null || node.Right is null || node.Size < 2 ||
                (long)node.Left.Size + node.Right.Size != node.Size)
                throw new InvalidDataException("Ungültige Verzweigung im gespeicherten Modell.");
            maximumFeature = Math.Max(maximumFeature, node.Feature);
            Validate(node.Left, depth + 1);
            Validate(node.Right, depth + 1);
        }
    }

    public void Fit(double[][] rows)
    {
        if (rows is null || rows.Length < 2 || rows[0] is null || rows[0].Length == 0 ||
            rows.Any(r => r is null || r.Length != rows[0].Length || r.Any(v => !double.IsFinite(v))))
            throw new ArgumentException("Mindestens zwei vollständige Trainingszeilen nötig.");
        Trees.Clear();
        SampleSize = Math.Min(128, rows.Length);
        FeatureCount = rows[0].Length;
        exactFeatureCount = true;
        var random = new Random(Seed);
        for (var i = 0; i < 100; i++)
        {
            var indexes = Enumerable.Range(0, rows.Length).ToArray();
            random.Shuffle(indexes);
            Trees.Add(Build(indexes.Take(SampleSize).Select(n => rows[n]).ToArray(), 0,
                (int)Math.Ceiling(Math.Log2(SampleSize)), random));
        }
    }

    private static Node Build(double[][] rows, int depth, int limit, Random random)
    {
        if (rows.Length <= 1 || depth >= limit) return new(rows.Length);
        var varying = Enumerable.Range(0, rows[0].Length)
            .Where(f => rows.Max(r => r[f]) > rows.Min(r => r[f])).ToArray();
        if (varying.Length == 0) return new(rows.Length);
        var feature = varying[random.Next(varying.Length)];
        var min = rows.Min(r => r[feature]);
        var max = rows.Max(r => r[feature]);
        var fraction = random.NextDouble();
        var split = min * (1 - fraction) + max * fraction;
        if (split <= min) split = Math.BitIncrement(min);
        var left = rows.Where(r => r[feature] < split).ToArray();
        var right = rows.Where(r => r[feature] >= split).ToArray();
        if (left.Length == 0 || right.Length == 0) return new(rows.Length);
        return new(rows.Length, feature, split, Build(left, depth + 1, limit, random), Build(right, depth + 1, limit, random));
    }

    public double Score(double[] row)
    {
        if (Trees.Count != 100) throw new InvalidOperationException("Modell ist nicht vollständig trainiert.");
        if (row is null || row.Length < FeatureCount || (exactFeatureCount && row.Length != FeatureCount) ||
            row.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("Messmuster passt nicht zum Modell oder enthält ungültige Werte.", nameof(row));
        return Math.Pow(2, -Trees.Average(tree => Path(tree, row, 0)) / ExpectedPath(SampleSize));
    }

    private static double Path(Node node, double[] row, int depth) => node.Feature < 0
        ? depth + ExpectedPath(node.Size)
        : Path(row[node.Feature] < node.Split ? node.Left! : node.Right!, row, depth + 1);

    private static double ExpectedPath(int n) => n <= 1 ? 0 : n == 2 ? 1
        : 2 * (Math.Log(n - 1) + 0.5772156649015329) - 2.0 * (n - 1) / n;
}
