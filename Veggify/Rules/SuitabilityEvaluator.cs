using Veggify.Models;

namespace Veggify.Rules;

public enum SuitabilityGrade { A, B, C, D, E }

public sealed class SuitabilityResult
{
    public SuitabilityResult(Crop crop, IReadOnlyList<RuleOutcome> outcomes, double score)
    {
        Crop = crop; Outcomes = outcomes; Score = score;
        Grade = score >= 0.80 ? SuitabilityGrade.A
              : score >= 0.60 ? SuitabilityGrade.B
              : score >= 0.40 ? SuitabilityGrade.C
              : score >= 0.20 ? SuitabilityGrade.D
              : SuitabilityGrade.E;
        LimitingFactor = outcomes.MinBy(o => o.Score)!;
    }

    public Crop Crop { get; }
    public IReadOnlyList<RuleOutcome> Outcomes { get; }
    public double Score { get; }
    public SuitabilityGrade Grade { get; }
    public RuleOutcome LimitingFactor { get; }

    public string GradeMeaning => Grade switch
    {
        SuitabilityGrade.A => "Highly suitable",
        SuitabilityGrade.B => "Suitable",
        SuitabilityGrade.C => "Moderately suitable",
        SuitabilityGrade.D => "Marginal",
        _ => "Not suitable",
    };
}

/// <summary>Composes injected rules; the weakest factor limits the final score (Liebig's law of the minimum).</summary>
public sealed class SuitabilityEvaluator
{
    private readonly IReadOnlyList<ISuitabilityRule> _rules;
    public SuitabilityEvaluator(IEnumerable<ISuitabilityRule> rules) => _rules = rules.ToList();

    public SuitabilityResult Evaluate(Crop crop, SiteConditions site)
    {
        var outcomes = _rules.Select(r => r.Evaluate(crop, site)).ToList();
        double weighted = outcomes.Sum(o => o.Score * o.Weight) / outcomes.Sum(o => o.Weight);
        double min = outcomes.Min(o => o.Score);
        double score = min <= 0 ? 0 : weighted * (0.6 + 0.4 * min);
        return new SuitabilityResult(crop, outcomes, score);
    }
}
