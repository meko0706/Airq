using System.Text.Json.Serialization;

namespace AirQLive.Core.Research;

public sealed record RoomReference(DateTimeOffset Time, double[] Values);

/// <summary>
/// A fitted, local k-nearest-neighbour novelty detector for the six room values.
/// Scaling and exemplars come exclusively from the supplied training partition;
/// the caller must calibrate its decision threshold on a separate later partition.
/// The model measures unfamiliarity, not the cause or safety of a room condition.
/// </summary>
public sealed record LearnedRoomModel
{
    public const int FeatureCount = 6;
    public const int MaximumReferences = 512;
    public const int Neighbours = 5;

    // CO₂ ppm, PM2.5/PM10 µg/m³, VOC index, temperature °C, humidity %.
    // Floors prevent a constant sensor in training from erasing a new signal.
    private static readonly double[] ScaleFloors = [5, 0.1, 0.1, 1, 0.05, 0.25];
    private readonly double[] _center;
    private readonly double[] _scale;
    private readonly RoomReference[] _references;

    public double[] Center => (double[])_center.Clone();
    public double[] Scale => (double[])_scale.Clone();
    public List<RoomReference> References => _references.Select(Copy).ToList();
    [JsonIgnore] public int ReferenceCount => _references.Length;

    [JsonConstructor]
    public LearnedRoomModel(double[] center, double[] scale, List<RoomReference> references)
    {
        ValidateValues(center, nameof(center));
        ValidateValues(scale, nameof(scale));
        if (scale.Any(value => value <= 0))
            throw new ArgumentException("Die gelernten Maßstäbe müssen positiv sein.", nameof(scale));
        if (references is null || references.Count is < 2 or > MaximumReferences)
            throw new ArgumentException("Das Raummodell benötigt 2 bis 512 Trainingsbeispiele.", nameof(references));
        foreach (var reference in references)
        {
            if (reference is null) throw new ArgumentException("Ein Trainingsbeispiel fehlt.", nameof(references));
            ValidateValues(reference.Values, nameof(references));
        }
        _center = (double[])center.Clone();
        _scale = (double[])scale.Clone();
        _references = references.Select(Copy).ToArray();
    }

    public static LearnedRoomModel Fit(IReadOnlyList<RoomReference> rows)
    {
        if (rows is null || rows.Count < 2)
            throw new ArgumentException("Mindestens zwei vollständige Trainingsminuten nötig.", nameof(rows));
        foreach (var row in rows)
        {
            if (row is null) throw new ArgumentException("Eine Trainingsminute fehlt.", nameof(rows));
            ValidateValues(row.Values, nameof(rows));
        }

        var center = new double[FeatureCount];
        var scale = new double[FeatureCount];
        for (var feature = 0; feature < FeatureCount; feature++)
        {
            var sorted = rows.Select(row => row.Values[feature]).Order().ToArray();
            center[feature] = Quantile(sorted, 0.5);
            var spread = Quantile(sorted, 0.75) / 1.349 - Quantile(sorted, 0.25) / 1.349;
            scale[feature] = Math.Max(ScaleFloors[feature], Math.Min(double.MaxValue, spread));
        }

        // Preserve real examples (including both ends of the training interval),
        // not averaged synthetic states. Sorting makes a shuffled input reproducible.
        var ordered = rows.OrderBy(row => row.Time).ToArray();
        var count = Math.Min(MaximumReferences, ordered.Length);
        var references = Enumerable.Range(0, count)
            .Select(index => ordered[(int)((long)index * (ordered.Length - 1) / (count - 1))])
            .ToList();
        return new LearnedRoomModel(center, scale, references);
    }

    /// <summary>Mean robust-normalised RMS distance to up to five training examples.</summary>
    public double Distance(double[] values)
    {
        ValidateValues(values, nameof(values));
        var nearest = _references.Select(reference => ReferenceDistance(values, reference.Values))
            .Order().Take(Math.Min(Neighbours, _references.Length)).ToArray();
        // An incremental mean remains finite even at the limits of double.
        // Distances are sorted and nonnegative, so each subtraction is safe.
        var mean = 0d;
        for (var index = 0; index < nearest.Length; index++)
            mean += (nearest[index] - mean) / (index + 1);
        return mean;
    }

    public RoomReference Closest(double[] values)
    {
        ValidateValues(values, nameof(values));
        var closest = _references.MinBy(reference => ReferenceDistance(values, reference.Values))!;
        return Copy(closest);
    }

    /// <summary>The same neighbours used by Distance, copied for an auditable explanation.</summary>
    public IReadOnlyList<RoomReference> Nearest(double[] values)
    {
        ValidateValues(values, nameof(values));
        return _references.OrderBy(reference => ReferenceDistance(values, reference.Values))
            .Take(Math.Min(Neighbours, _references.Length)).Select(Copy).ToArray();
    }

    /// <summary>Also available to persistence callers explicitly validating a restored model.</summary>
    public void Validate()
    {
        // The constructor validates and copies every field. Public accessors also
        // copy, so there is no mutable external route to invalidate this instance.
        ValidateValues(_center, nameof(Center));
        ValidateValues(_scale, nameof(Scale));
        if (_scale.Any(value => value <= 0) || _references.Length is < 2 or > MaximumReferences)
            throw new InvalidDataException("Ungültiges gespeichertes Raummodell.");
        foreach (var reference in _references) ValidateValues(reference.Values, nameof(References));
    }

    private double ReferenceDistance(double[] values, double[] reference)
    {
        Span<double> deltas = stackalloc double[FeatureCount];
        var largest = 0d;
        for (var feature = 0; feature < FeatureCount; feature++)
        {
            var difference = values[feature] - reference[feature];
            var delta = double.IsFinite(difference)
                ? Math.Abs(difference / _scale[feature])
                : Math.Abs(values[feature] / _scale[feature] - reference[feature] / _scale[feature]);
            deltas[feature] = Math.Min(double.MaxValue, delta);
            largest = Math.Max(largest, deltas[feature]);
        }
        if (largest == 0) return 0;
        var squares = 0d;
        foreach (var delta in deltas) squares += Math.Pow(delta / largest, 2);
        return largest * Math.Sqrt(squares / FeatureCount);
    }

    private static double Quantile(double[] sorted, double fraction)
    {
        var position = (sorted.Length - 1) * fraction;
        var lower = (int)position;
        var weight = position - lower;
        if (weight == 0) return sorted[lower];
        return sorted[lower] * (1 - weight) + sorted[lower + 1] * weight;
    }

    private static void ValidateValues(double[]? values, string parameter)
    {
        if (values is null || values.Length != FeatureCount || values.Any(value => !double.IsFinite(value)))
            throw new ArgumentException("Sechs vollständige, endliche Sensorwerte nötig.", parameter);
    }

    private static RoomReference Copy(RoomReference reference) => new(reference.Time, (double[])reference.Values.Clone());
}
