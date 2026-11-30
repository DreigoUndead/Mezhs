using System.Text.RegularExpressions;
using Mezhs.Agent.Commands;
using Mezhs.Agent.Configuration;
using Mezhs.Agent.Models;
using Mezhs.Configuration;
using YamlDotNet.RepresentationModel;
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
        YamlMappingNode policiesNode,
        YamlMappingNode defaultMessages,
        IReadOnlyDictionary<string, string>? instructionTexts = null)
    {
        if (policiesNode.Children.Count == 0)
            throw new InvalidOperationException("At least one agent policy must be configured.");

        var result = new Dictionary<string, PolicyContext>(StringComparer.OrdinalIgnoreCase);
        var messagesKey = new YamlScalarNode("messages");
        foreach (var (key, node) in policiesNode.Children)
        {
            var id = (key as YamlScalarNode)?.Value?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("Agent policy id cannot be empty.");
            if (node is not YamlMappingNode policyNode)
                throw new InvalidOperationException($"policies.{id} must be a YAML mapping.");

            var messages = new YamlMappingNode();
            YamlConfig.Merge(messages, defaultMessages);
            if (policyNode.Children.TryGetValue(messagesKey, out var overrides))
            {
                if (overrides is not YamlMappingNode messageOverrides)
                    throw new InvalidOperationException($"policies.{id}.messages must be a YAML mapping.");
                YamlConfig.Merge(messages, messageOverrides);
            }

            var effective = new YamlMappingNode();
            foreach (var entry in policyNode.Children)
                effective.Add(entry.Key, entry.Value);
            effective.Children[messagesKey] = messages;
            var definition = YamlModelMapper.Map<PolicyDefinition>(effective, $"policies.{id}");

            if (!result.TryAdd(id, Compile(id, definition, instructionTexts)))
                throw new InvalidOperationException($"Duplicate agent policy id '{id}'.");
        }
        return result;
    }

    private PolicyContext Compile(string id, PolicyDefinition definition, IReadOnlyDictionary<string, string>? instructionTexts)
    {
        var commands = definition.Commands!;
        var completion = definition.Completion!;
        var limits = definition.Limits!;
        var name = string.IsNullOrWhiteSpace(definition.Name) ? id : definition.Name.Trim();
        var connectionId = definition.ConnectionId!.Trim();
        var defaultModel = string.IsNullOrWhiteSpace(definition.DefaultModel)
            ? null
            : definition.DefaultModel.Trim();
        var instructions = ExpandInstructions(id, definition.Instructions?.Trim() ?? string.Empty, instructionTexts);

        var settings = new PolicySettings(
            name,
            connectionId,
            defaultModel,
            instructions,
            new PolicyCommandSettings(
                NormalizeCommandNames(commands.Allow, $"policies.{id}.commands.allow"),
                NormalizeCommandNames(commands.Deny, $"policies.{id}.commands.deny")),
            new PolicyEnvironmentSettings(
                NormalizeEnvironmentNames(definition.Environment.Allow, $"policies.{id}.environment.allow")),
            new PolicyCompletionSettings(
                completion.RequireDone,
                NormalizeCommandNames(
                    completion.RequiredSuccessfulCommands,
                    $"policies.{id}.completion.requiredSuccessfulCommands")),
            new PolicyLimitsSettings(limits.CommandTimeoutSeconds),
            definition.Messages!);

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

    private static IReadOnlyList<string> NormalizeCommandNames(
        IEnumerable<string>? values,
        string path)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in values ?? [])
        {
            var value = raw?.Trim().ToUpperInvariant() ?? string.Empty;
            if (!Registry.TryGet(value, out var definition) || definition.Behavior == CommandBehavior.Complete)
                throw new InvalidOperationException($"{path} contains unknown executable command '{raw}'.");
            if (seen.Add(value))
                result.Add(value);
        }
        return result;
    }

    private static IReadOnlyList<string> NormalizeEnvironmentNames(
        IEnumerable<string>? values,
        string path)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in values ?? [])
        {
            var value = raw?.Trim() ?? string.Empty;
            if (value.Length == 0 || value.Contains('=') || value.Contains('\0'))
                throw new InvalidOperationException($"{path} contains invalid environment variable name '{raw}'.");
            if (value.StartsWith("MEZHS_", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"{path} cannot allow reserved MEZHS_ environment variable '{value}'.");
            if (seen.Add(value))
                result.Add(value);
        }
        return result;
    }
}