using System.Text.RegularExpressions;
using Mezhs.Agent.Commands;
using Mezhs.Agent.Models;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Mezhs.Agent.Policy;

public sealed class PolicyDecoder
{
    private static readonly Regex InstructionReference = new(@"^\{([a-z][a-z0-9_-]*)\}$", RegexOptions.CultureInvariant);
    private readonly ISerializer _serializer = new SerializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .DisableAliases()
        .Build();

    public IReadOnlyDictionary<string, PolicyContext> DecodePolicies(
        IReadOnlyDictionary<string, PolicySettings> policies,
        IReadOnlyDictionary<string, string>? instructionTexts = null)
    {
        var result = policies.ToDictionary(entry => entry.Key, entry => Compile(entry.Key, entry.Value, instructionTexts), StringComparer.OrdinalIgnoreCase);
        return new System.Collections.ObjectModel.ReadOnlyDictionary<string, PolicyContext>(result);
    }

    private PolicyContext Compile(string id, PolicySettings settings, IReadOnlyDictionary<string, string>? instructionTexts)
    {
        Shell.ValidateDefaults(settings.Limits);
        var instructions = ExpandInstructions(id, settings.Instructions, instructionTexts);
        settings = settings.WithInstructions(instructions);

        return new PolicyContext(
            id,
            settings,
            CompileModelInstructions(settings),
            _serializer.Serialize(settings),
            CompileCompletionClaim(settings),
            CompileCompletionValidators(settings),
            CompileActionRules(settings));
    }

    private static string ExpandInstructions(
        string policyId,
        string template,
        IReadOnlyDictionary<string, string>? texts)
    {
        // Expand only when every non-empty line is a reference. Mixed prose stays literal.
        // References resolve one level deep; do not recursively expand shared texts.
        var references = template.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (references.Length == 0 || references.Any(reference => !InstructionReference.IsMatch(reference)))
            return template;

        var expanded = new List<string>(references.Length);
        foreach (var reference in references)
        {
            var id = InstructionReference.Match(reference).Groups[1].Value;
            if (texts is null || !texts.TryGetValue(id, out var value))
                throw new InvalidOperationException(
                    $"policies.{policyId}.instructions references unknown text '{id}' in adjacent instructions.yaml.");
            if (InstructionReference.IsMatch(value))
                throw new InvalidOperationException(
                    $"Instruction text '{id}' contains another reference. Only direct references are supported.");
            expanded.Add(value);
        }
        return string.Join("\n\n", expanded);
    }

    private static Func<PolicyCompletionContext, bool> CompileCompletionClaim(
        PolicySettings settings) =>
        settings.Completion.RequireDone
            ? context => context.CompletionClaimed
            : _ => true;

    private static IReadOnlyList<Func<PolicyCompletionContext, string?>> CompileCompletionValidators(
        PolicySettings settings)
    {
        var required = settings.Completion.RequiredSuccessfulCommands;
        if (required.Count == 0)
            return [];

        return
        [
            context =>
            {
                var missing = required.Where(command => !context.Execution.Evidence.Any(evidence =>
                        string.Equals(evidence.CommandName, command, StringComparison.OrdinalIgnoreCase) &&
                        evidence.Status == AgentExecutionStatus.Completed))
                    .ToArray();
                return missing.Length == 0
                    ? null
                    : $"Completion requires successful command evidence for {string.Join(", ", missing.Select(command => $"<{command}>"))}.";
            }
        ];
    }

    private static IReadOnlyList<Func<PolicyActionContext, PolicyActionRuleResult>> CompileActionRules(
        PolicySettings settings)
    {
        var allowed = settings.Commands.Allow.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var denied = settings.Commands.Deny.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return
        [
            context => denied.Contains(context.Action.Command.Name)
                ? new PolicyActionRuleResult(
                    PolicyActionRuleDecision.Deny,
                    $"Policy explicitly denies {context.Action.Command.Name} actions.")
                : allowed.Contains(context.Action.Command.Name)
                    ? new PolicyActionRuleResult(PolicyActionRuleDecision.Allow)
                    : new PolicyActionRuleResult(PolicyActionRuleDecision.None)
        ];
    }

    private static string CompileModelInstructions(PolicySettings settings)
    {
        var rules = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.Instructions))
            rules.Add(settings.Instructions);

        var shell = Registry.Get(CommandBehavior.Shell);
        if (settings.Commands.Allow.Contains(shell.Name, StringComparer.OrdinalIgnoreCase) &&
            !settings.Commands.Deny.Contains(shell.Name, StringComparer.OrdinalIgnoreCase))
        {
            rules.Add(
                $"Authoritative runtime protocol, overriding conflicting older local instructions: to execute shell text, write <{shell.Name}>shell text</{shell.Name}> anywhere in the reply. " +
                "The body is passed to the host shell unchanged, including whitespace.");
            var limits = settings.Limits;
            rules.Add(FormattableString.Invariant($"Optional SH parameters: timeout (positive seconds), limit (nonnegative lines; 0 disables abbreviation), limitStart and limitEnd (nonnegative preview counts), regex (line filter; empty disables it). Explicit values override policy defaults: timeout={limits.CommandTimeoutSeconds}, limit={limits.CommandOutputLimit}, limitStart={limits.CommandOutputLimitStart}, limitEnd={limits.CommandOutputLimitEnd}, regex={System.Text.Json.JsonSerializer.Serialize(limits.CommandOutputRegex)}."));
            rules.Add("Regex filtering precedes line abbreviation. Implicit preview counts fit within the limit; incompatible explicit counts and invalid parameters fail that SH without launching it. Full captured evidence remains in Executor history; use the provided Get command to retrieve it without rerunning the original. The independent model-prompt character safeguard still applies to retrieval.");
        }

        if (settings.Commands.Allow.Contains("ATTACH", StringComparer.OrdinalIgnoreCase) &&
            !settings.Commands.Deny.Contains("ATTACH", StringComparer.OrdinalIgnoreCase))
            rules.Add("Authoritative runtime protocol, overriding conflicting older local instructions: to stage attachments, write <ATTACH>one file path per line</ATTACH> anywhere in your reply. Staging alone does not send a message; MEŽS includes the files in the next ordinary turn. Do not use /v1/messages from shell.");

        if (settings.Completion.RequireDone)
        {
            var done = Registry.Get(CommandBehavior.Complete);
            rules.Add(
                $"Signal completion with <{done.Name}> anywhere in your reply. " +
                $"If <{done.Name}> follows executable commands in the same reply, MEŽS may finish immediately after those commands succeed and completion policy is satisfied; omit <{done.Name}> when you need to inspect their results first.");
        }

        if (settings.Completion.RequiredSuccessfulCommands.Count > 0)
        {
            rules.Add(
                $"Completion requires successful execution evidence for: {string.Join(", ", settings.Completion.RequiredSuccessfulCommands.Select(command => $"<{command}>"))}.");
        }
        return string.Join("\n", rules);
    }

}
