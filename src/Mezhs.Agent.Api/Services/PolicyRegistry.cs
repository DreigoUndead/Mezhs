using Mezhs.Agent.Configuration;
using Mezhs.Agent.Models;
using Mezhs.Agent.Policy;

namespace Mezhs.Agent.Services;

public sealed class PolicyRegistry
{
    private readonly IReadOnlyDictionary<string, PolicyContext> _policies;

    public PolicyRegistry(IReadOnlyDictionary<string, PolicySettings> policies, IReadOnlyDictionary<string, string> instructionTexts)
    {
        _policies = new PolicyDecoder().DecodePolicies(policies, instructionTexts);
    }

    public PolicyContext Get(string policyId)
    {
        policyId = policyId?.Trim() ?? string.Empty;
        if (!_policies.TryGetValue(policyId, out var policy))
            throw new ResourceNotFoundException($"Agent policy '{policyId}' was not found.");
        return policy;
    }

    public AgentPolicyView GetView(string policyId)
    {
        var policy = Get(policyId);
        return new AgentPolicyView(
            policy.Id,
            policy.Name,
            policy.ConnectionId,
            policy.DefaultModel,
            policy.ModelInstructions,
            policy.Snapshot);
    }

    public IReadOnlyList<AgentPolicyView> GetViews() =>
        _policies.Keys
            .Select(GetView)
            .ToArray();

    public string Snapshot(string policyId) => Get(policyId).Snapshot;
}
