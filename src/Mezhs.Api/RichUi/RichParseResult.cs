using Mezhs.Api.Contracts.RichUi;

namespace Mezhs.Api.RichUi;

// Host-side only. Never serialize command candidates as executable frontend controls.
public sealed record RichCommandCandidate(string Name, string? Body, RichSourceSpan SourceSpan, IReadOnlyDictionary<string, string>? Parameters = null);
public sealed record RichParseResult(RichDocument Document, IReadOnlyList<RichCommandCandidate> Commands);
