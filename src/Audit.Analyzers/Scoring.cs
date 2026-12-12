using System.Globalization;

namespace Audit.Analyzers;

/// <summary>
/// Weights and limits of the effort and risk formulas. The defaults are starting guesses that have
/// not been calibrated on real estates. Thresholds are fixed, so that scans can be compared.
/// </summary>
public sealed class ScoringOptions
{
    public EffortWeights Effort { get; set; } = new();
    public RiskWeights Risk { get; set; } = new();
    public Thresholds Thresholds { get; set; } = new();

    /// <summary>Upper limits of the S, M and L bands. Above the last one is XL.</summary>
    public List<double> Bands { get; set; } = [0.25, 0.5, 0.75];

    internal string? Problem()
    {
        if (Effort is null || Risk is null || Thresholds is null || Bands is null) return "a scoring entry is empty.";
        double[] weights = [Effort.Size, Effort.Complexity, Effort.Blockers, Risk.Blockers, Risk.Coupling, Risk.Complexity, Risk.Coverage];
        if (weights.Any(w => !(w >= 0 && double.IsFinite(w)))) return "scoring weights must not be negative.";
        if (!(Thresholds.Loc > 0 && Thresholds.Complexity > 1 && Thresholds.BlockerPoints > 0 && Thresholds.Coupling > 0))
            return "scoring thresholds must be positive, and complexity above 1.";
        return Bands.Count == 3 && Bands[0] < Bands[1] && Bands[1] < Bands[2] ? null : "bands must be three increasing numbers.";
    }

    public string Describe() => string.Create(CultureInfo.InvariantCulture,
        $"Effort = {Effort.Size} size + {Effort.Complexity} complexity + {Effort.Blockers} blockers. Risk = {Risk.Blockers} blockers + {Risk.Coupling} coupling + {Risk.Complexity} complexity + {Risk.Coverage} untested share. Each input is scaled to 0 to 1: size against {Thresholds.Loc} lines, average method complexity against {Thresholds.Complexity}, blocker points against {Thresholds.BlockerPoints} (blocker 8, high 4, medium 2, low 1), coupling against {Thresholds.Coupling} module dependencies in and out. Bands: S below {Bands[0]}, M below {Bands[1]}, L below {Bands[2]}, otherwise XL. An unknown input is left out and the other weights are rescaled.");

    /// <summary>The weighted mean of the inputs that are known, or null if none is.</summary>
    internal static double? Score(params (double Weight, double? Value)[] terms)
    {
        var known = terms.Where(t => t.Value is not null).ToList();
        var total = known.Sum(t => t.Weight);
        return total > 0 ? known.Sum(t => t.Weight * Math.Clamp(t.Value!.Value, 0, 1)) / total : null;
    }

    internal string Band(double? score) => score is not { } value ? "unknown"
        : value < Bands[0] ? "S" : value < Bands[1] ? "M" : value < Bands[2] ? "L" : "XL";
}

public sealed class EffortWeights
{
    public double Size { get; set; } = 0.35;
    public double Complexity { get; set; } = 0.25;
    public double Blockers { get; set; } = 0.40;
}

public sealed class RiskWeights
{
    public double Blockers { get; set; } = 0.40;
    public double Coupling { get; set; } = 0.25;
    public double Complexity { get; set; } = 0.20;
    public double Coverage { get; set; } = 0.15;
}

public sealed class Thresholds
{
    public double Loc { get; set; } = 50_000;
    public double Complexity { get; set; } = 10;
    public double BlockerPoints { get; set; } = 40;
    public double Coupling { get; set; } = 10;
}
