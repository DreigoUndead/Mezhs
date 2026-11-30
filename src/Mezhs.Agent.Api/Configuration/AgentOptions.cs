using System.ComponentModel.DataAnnotations;
using Mezhs.Agent.Policy;
using YamlDotNet.Serialization;

namespace Mezhs.Agent.Configuration;

public sealed class AgentOptions
{
    public int Version { get; set; } = 1;

    public AgentServerOptions Server { get; set; } = new();

    [Required]
    public string AgentStorage { get; set; } = "data/agent.sqlite";

    [Required]
    public string Workspace { get; set; } = ".";

    public AgentRuntimeMessages Messages { get; set; } = new();

    [YamlMember(Alias = "policies")]
    public Dictionary<string, object?> PolicyDefinitions { get; set; } = [];

    [YamlIgnore]
    public IReadOnlyDictionary<string, PolicyContext> Policies { get; set; } =
        new Dictionary<string, PolicyContext>(StringComparer.OrdinalIgnoreCase);
}

public sealed class AgentServerOptions
{
    public string Listen { get; set; } = "http://127.0.0.1:5060";
}

public sealed class AgentRuntimeMessages
{
    [Required]
    public string? Continue { get; init; }

    [Required]
    public string? PolicyCorrection { get; init; }

    [Required]
    public string? CommandCorrection { get; init; }

    [Required]
    public string? CommandResults { get; init; }

    [Required]
    public string? ProtocolIntro { get; init; }

    [Required]
    public string? ShellContext { get; init; }
}
