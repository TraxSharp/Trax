---
title: IFailureRedactor
description: Reference for IFailureRedactor, which rewrites a failed run's message and stack trace before Trax records them, and how the stored text is bounded.
type: reference
area: effects
parent: Configuration
grand_parent: SDK Reference
nav_order: 32
package: Trax.Effect
namespace: Trax.Effect.Services.FailureRedactor
source:
  - Trax.Effect/src/Trax.Effect/Services/FailureRedactor/IFailureRedactor.cs
---

# IFailureRedactor

Rewrites a failure's message, and its stack trace, before Trax records them on the run. An exception message often quotes what the failing code was handling: a connection string, a token, a customer's address. Without a redactor, that text is stored in `trax.metadata` as it is, and reaches everything that reads the run: the operations console, the API's run detail, lifecycle hooks and broadcasts. Optional: with none registered, the text is recorded as it is.

## Signature

```csharp fragment
namespace Trax.Effect.Services.FailureRedactor;

public interface IFailureRedactor
{
    string RedactMessage(string message);
    string? RedactStackTrace(string stackTrace) => stackTrace;
}
```

## Parameters

| Member | Parameter | Description |
|--------|-----------|-------------|
| `RedactMessage` | `message` | The failure's message as Trax would record it: the junction's record of it, or the exception's own message. Returns the text to record |
| `RedactStackTrace` | `stackTrace` | The failure's stack trace. Returns the text to record, or null to record none. Records it unchanged unless overridden |

## Behavior

There is no builder method: the redactor is registered in the container. Trax resolves one `IFailureRedactor` from the
service provider, so the last registration wins.

| Situation | What is recorded |
|---|---|
| No redactor registered | The message and stack trace as they are, cut to their stored length |
| A train's run fails | The redactor's message and stack trace, cut to their stored length |
| Trax fails a run before its train started (an input the dispatcher cannot read, a submit that failed, a run the mediator could not start) | The same: the redactor is applied there too |
| The redactor returns text longer than the stored length | The text, cut to the stored length |
| The redactor throws | `Metadata.WithheldFailureReason` as the message, no stack trace, and the redactor's exception logged as a warning. The text it was asked to hide is never recorded |
| A run on a remote runner fails | The runner's redactor rewrites the runner's row; the reply carries the junction's message, and the calling side's redactor rewrites what the calling side records |

The stored message is cut to 2,000 UTF-16 characters (`Metadata.MaxFailureReasonLength`) and the stack trace to 4,000 (`Metadata.MaxStackTraceLength`), the lengths the log table keeps of an exception, without splitting a surrogate pair. The cut applies with or without a redactor, after it runs. Up to 1.72.0 neither was cut.

What a redactor does not touch: the exception the caller receives (it is rethrown unchanged), the failure's type, junction and class (Trax produces those), the host's own log lines, and the log table (`trax.log`), which records what the logger is given. Mark a train's input and output members with [`[TraxSensitive]`](/docs/sdk-reference/configuration/save-train-parameters) to mask them in the stored copies.

## Example

```csharp compile
using Trax.Effect.Services.FailureRedactor;

services.AddSingleton<IFailureRedactor, PasswordRedactor>();

public sealed class PasswordRedactor : IFailureRedactor
{
    public string RedactMessage(string message)
    {
        var at = message.IndexOf("Password=", StringComparison.OrdinalIgnoreCase);
        if (at < 0)
            return message;

        var end = message.IndexOf(';', at);
        return message[..at] + "Password=***" + (end < 0 ? "" : message[end..]);
    }
}
```

## See also

- [Metadata](/docs/effect/metadata#failure-fields), where a failure is stored
- [IFailureClassifier](/docs/sdk-reference/configuration/i-failure-classifier), the other hook on a failed run
