namespace Mezhs.Api.RichUi;

// Shared bounded lexical readers. No tag catalog, containment stack, host
// command recognition, rendering or side effects belong in this file.
internal sealed record RichTagToken(string Name, bool Closing, bool SelfClosing, int Start, int End,
    string RawAttributes);

internal static class RichTagSyntaxReader
{
    // Comments and CDATA are syntax sections, never registered UI controls.
    // The caller decides whether a section is opaque in the current context.
    internal static bool TrySkipOpaqueSection(string source, int at, int end, out int next)
    {
        var comment = source.AsSpan(at).StartsWith("<!--", StringComparison.Ordinal);
        var cdata = !comment && source.AsSpan(at).StartsWith("<![CDATA[", StringComparison.Ordinal);
        next = at;
        if (!comment && !cdata) return false;
        var terminator = comment ? "-->" : "]]>";
        var stop = source.IndexOf(terminator, at + (comment ? 4 : 9), StringComparison.Ordinal);
        next = stop < 0 || stop + terminator.Length > end ? -1 : stop + terminator.Length;
        return true;
    }

    // Lexes only one tag token. The sole authoritative structural matcher
    // remains RichDocumentParser.FindRootTags.
    internal static bool TryReadTag(string source, int from, int end, int maxTagLength, out RichTagToken tag)
    {
        tag = null!;
        var i = from + 1;
        var closing = i < end && source[i] == '/';
        if (closing) i++;
        var startName = i;
        if (i >= end || !char.IsLetter(source[i])) return false;
        while (i < end && (char.IsLetterOrDigit(source[i]) || source[i] is '-' or '_')) i++;
        var name = source[startName..i];
        if (i >= end || (source[i] != '>' && source[i] != '/' && !char.IsWhiteSpace(source[i])))
            return false;
        var attrStart = i;
        var quote = '\0';
        var braces = 0;
        for (; i < end && i - from < maxTagLength; i++)
        {
            var c = source[i];
            if (quote != '\0')
            {
                if (c == '\\' && i + 1 < end) { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '\'' or '"' or '`') { quote = c; continue; }
            if (c == '{') { braces++; continue; }
            if (c == '}' && braces > 0) { braces--; continue; }
            if (c != '>' || braces != 0) continue;
            var attributes = source[attrStart..i];
            var selfClosing = attributes.TrimEnd().EndsWith('/');
            if (selfClosing) attributes = attributes.TrimEnd()[..^1];
            if (closing && (selfClosing || !string.IsNullOrWhiteSpace(attributes)))
                return false; // Malformed closing markup is inert text.
            tag = new RichTagToken(name, closing, selfClosing, from, i + 1, attributes);
            return true;
        }
        return false; // Incomplete tag syntax remains ordinary text.
    }

}
