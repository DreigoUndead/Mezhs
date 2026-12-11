# Console framework

See the [Agent tools reference](AgentToolsAndCommandProtocol.md) for currently documented tools.

## Console design record

These sections preserve the original design record, including historical terminology, proposed interfaces and examples. Current specifications and source take precedence over unverified details. Read only when relevant.

### 11. MEŽS Console Framework

MEŽS should have a reusable C# console application framework.

The purpose is to make new agent-callable applications extremely cheap to build.

Applications should mostly consist of business methods.

The framework should provide:

- command discovery using reflection;
- command attributes or equivalent metadata;
- argument parsing;
- argument binding;
- type conversion;
- validation;
- automatic help;
- standard error handling;
- execution-context discovery;
- optional machine-readable output.

A new utility application should not repeatedly implement argument parsing and help screens.

### 12. CLI Syntax Should Stay Human-Friendly

Agents should preferably call utilities using ordinary command-line syntax rather than constructing JSON command objects.

For example:

```text
reminder add "Transfer wine batch 12" --after 4d
```

is preferable to requiring a large JSON structure.

The same commands should be pleasant for:

- humans;
- shell scripts;
- agents.

Structured formats remain useful for **results**, where machine interpretation is valuable.

### 13. Type Conversion and Help

Every CLI argument initially arrives as text.

The console framework therefore needs a type-binding system.

Built-in converters should eventually support:

- string;
- integer types;
- floating-point types;
- boolean;
- enums;
- nullable values;
- DateTime / DateTimeOffset;
- TimeSpan or duration;
- arrays / enumerable values;
- possibly paths and other common semantic types.

Converters should know both:

1. how to parse a value;
2. how to describe their accepted format.

The help system should derive its documentation from exactly the same converter used for parsing.

Therefore the documentation and implementation cannot silently drift apart.

For example:

```text
startDate : DateTime
Format: yyyy-MM-dd HH:mm
Example: 2026-08-18 14:30
```

Array syntax should initially remain deliberately simple.

### 14. Help Is Part of the Machine Interface

Every framework application should automatically expose help.

Help should be able to describe:

- available commands;
- command descriptions;
- required parameters;
- optional parameters;
- types;
- formats;
- examples.

The Agent should therefore be able to discover how unfamiliar applications work instead of having every command permanently encoded into its prompt.

The framework itself should provide the help command.
### 26. Console Base Return Objects

Machine-readable JSON should not become the default output contract for MEŽS CLI applications.

They are CLI applications and should remain pleasant to inspect manually.

`Mezhs.Console` should gain a reusable return-object abstraction, conceptually:

```csharp
public abstract class ReturnObjectBase
{
    public override string ToString();

    public static T Parse<T>(string value)
        where T : ReturnObjectBase;

    public static IReadOnlyList<T> ParseMany<T>(string value)
        where T : ReturnObjectBase;
}
```

The exact generic/static API can be adjusted to fit C# cleanly, but the behavior is the contract.

#### Human-readable object format

An object should be rendered as named properties:

```text
Id: 123
Status: Running
Command: "dotnet build"
Directory: D:\Projects\Mezhs
TimeoutSeconds: 86400
ExitCode: null
Result: null
Error: null
```

This is preferred over:

```text
[123 Running "dotnet build" ...]
```

and over JSON.

Property names make the output understandable and avoid making parsing depend on property position.

#### Enumerable return format

An enumerable of return objects should use a clear separator line:

```text
Id: 123
Status: Running
Command: "dotnet build"

------------------------------------

Id: 122
Status: Completed
Command: "git status"
ExitCode: 0
```

The separator must be a Console Base constant used by both formatting and parsing.

#### Value grammar

The right-hand side of each property should reuse the existing Console parser/value grammar wherever possible:

- scalar values;
- quoted strings;
- escaped quotes/backslashes;
- `null`;
- enums;
- nullable values;
- dates/times supported by the binder;
- existing collection syntax where appropriate.

Example:

```text
Command: "echo foo: bar"
```

Parsing must split the property at the first structural `:` and then parse the value using the existing value parser/binder.

#### Multiline strings

Do not invent a second indentation/block-string grammar merely for output.

A multiline result can remain a quoted Console value:

```text
Result: "stdout: first line
second line
third line"
```

The existing quote/escape grammar should remain the source of truth.

#### Parse by property name

Parsing must use property names, not output order.

Property order is for human readability only.

This makes adding a new property later much less destructive.

Unknown properties may be ignored for forward compatibility if doing so does not hide malformed required data.

Malformed known properties must fail clearly rather than silently falling back to defaults.

#### Round-trip invariant

Console Base should guarantee:

> **For supported return-object property types, `Parse<T>(value.ToString())` recreates an equivalent object.**

This must be tested for:

- strings with spaces;
- strings containing `:`;
- literal string `"null"` versus null;
- quotes/backslashes;
- multiline strings;
- integers;
- nullable values;
- enums;
- dates/times used by Executor;
- enumerable return objects;
- separator text occurring inside a quoted multiline property value.

A naïve `Split("------------------------------------")` is not sufficient if that exact line appears inside a quoted result. Enumerable parsing must respect the existing quote grammar/top-level structure.

---
