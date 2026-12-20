using IronNet.Core.Billing;
using IronNet.Core.Options;

namespace IronNet.Data.Billing;

/// <summary>Bound from "IronNet:Services:Billing".</summary>
public sealed class BillingOptions : IValidatedOptions
{
    /// <summary>Plans by code.</summary>
    public Dictionary<string, PlanDefinition> Plans { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The plan of owners without a (live) subscription; must be in <see cref="Plans"/>.</summary>
    public string DefaultPlan { get; set; } = "free";

    /// <summary>Days a past-due subscription keeps its plan before it expires.</summary>
    public int GraceDays { get; set; } = 3;

    /// <summary>How often the background service settles trials, past-due and cancelled subscriptions.</summary>
    public int MaintenanceIntervalMinutes { get; set; } = 15;

    public IEnumerable<string> Validate()
    {
        var errors = new OptionErrors()
            .When(Plans.Count == 0, "Plans: define at least the default plan")
            .When(Plans.Count > 0 && !Plans.ContainsKey(DefaultPlan), $"DefaultPlan: \"{DefaultPlan}\" is not in Plans")
            .AtLeast(GraceDays, 0, "GraceDays")
            .AtLeast(MaintenanceIntervalMinutes, 1, "MaintenanceIntervalMinutes");
        foreach (var (code, plan) in Plans)
            errors.When(plan.Price < 0, $"Plans:{code}:Price: must not be negative")
                .When(plan.TrialDays < 0, $"Plans:{code}:TrialDays: must not be negative");
        return errors;
    }
}
