using CSweet.Agent.SDK;
using System.Text.Json;

namespace CSweet.Agent.BusinessAffairs.RecordsCoordinator;

public sealed class ChecklistAgent : CSweetAgentBase
{
    public const string Capability = "business-affairs.record-checklist.v1";
    public override string AgentId => "com.csweet.business-affairs.records-coordinator";
    public override string Version => "0.1.1";

    protected override Task<AgentWorkResult> ExecuteCapabilityCoreAsync(AgentCapabilityRequest request,
        AgentRuntimeContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Capability != Capability)
            return Task.FromResult(AgentWorkResult.Failure("Unsupported capability."));
        var checks = ValidateAndReview(request.Arguments);
        return Task.FromResult(checks == null
            ? AgentWorkResult.Failure("Supply a supported topic and unique evidence categories only.", "review.invalid")
            : AgentWorkResult.Success(new { checks }));
    }

    private static string[]? ValidateAndReview(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object || input.EnumerateObject().Count() != 3 ||
            !input.TryGetProperty("idempotencyKey", out var id) || id.ValueKind != JsonValueKind.String ||
            id.GetString() is not { Length: > 0 and <= 128 } key ||
            !key.All(c => char.IsAsciiLetterOrDigit(c) || c is ':' or '_' or '-') ||
            !input.TryGetProperty("topic", out var kind) || kind.ValueKind != JsonValueKind.String ||
            !input.TryGetProperty("facts", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > 5)
            return null;

        var topic = kind.GetString();
        string[]? categories = topic switch
        {
            "permit" => ["agency", "location", "instructions", "receipt"],
            "annual-report" => ["agency", "instructions", "receipt"],
            "agreement" => ["copy", "parties", "notice", "renewal"],
            "governance" => ["agenda", "minutes", "decisions", "approvals"],
            "privacy" => ["data-types", "purposes", "recipients", "retention"],
            _ => null
        };
        if (categories == null) return null;
        HashSet<string> fields = [];
        HashSet<string> facts = [];
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } fact || !facts.Add(fact)) return null;
            if (fact.StartsWith("have=", StringComparison.Ordinal))
            {
                if (!categories.Contains(fact[5..])) return null;
                continue;
            }
            var pair = fact.Split('=', 2);
            if (pair.Length != 2 || !fields.Add(pair[0])) return null;
            string[] allowed = pair[0] switch
            {
                "source" => ["notice", "registry", "agreement", "calendar"],
                _ => []
            };
            if (!allowed.Contains(pair[1])) return null;
        }

        return Review(topic!, facts);
    }

    private static string[]? Review(string topic, HashSet<string> facts)
    {
        bool Missing(string name) => !facts.Contains("have=" + name);
        bool dated = facts.Any(f => f.StartsWith("source=", StringComparison.Ordinal));
        List<string> checks = [];
        switch (topic)
        {
            case "permit" or "annual-report":
                if (!dated || Missing("agency") || Missing("instructions")) checks.Add("source");
                if (Missing("receipt")) checks.Add("receipt");
                checks.Add("renewal");
                break;
            case "agreement":
                if (!dated || Missing("copy")) checks.Add("source");
                if (Missing("parties") || Missing("notice")) checks.Add("notice");
                if (Missing("renewal") || dated) checks.Add("renewal");
                break;
            case "governance":
                if (Missing("minutes") || Missing("approvals") || Missing("decisions")) checks.Add("governance");
                if (Missing("agenda")) checks.Add("source");
                checks.Add("retention");
                break;
            case "privacy":
                if (Missing("data-types") || Missing("purposes") || Missing("recipients")) checks.Add("privacy");
                checks.Add("retention");
                break;
        }
        return checks.Take(3).ToArray();
    }
}
