# Expand the prompt clickable region

## What
Make the full non-interactive area inside the prompt composer border focus the message textarea when clicked.

## Why
The user must currently click the textarea itself. Clicking the keyboard shortcut hint or empty space must also give focus to the textarea.

## Where
Mezhs.Web.Lib: ChatSurface.tsx contains the shared ChatComposer used by Agent Web. MezhsChatApp.tsx contains the ordinary Web composer.

## Documentation
- .docs/architecture/WebArchitecture.md
- .docs/architecture/ArchitecturePrinciples.md
- .docs/routine/Build.md
- .docs/routine/Testing.md
- .docs/routine/IsolatedInstance.md
- .docs/changes/implemented/ui-typing-lag/plan.md

## Requirements
- Focus the textarea when the user clicks the keyboard shortcut hint or other non-interactive space inside the composer border.
- Apply this behavior to ordinary Web and Agent Web.
- Preserve native textarea editing and text selection.
- Preserve the behavior of attachment, send, file removal and Agent side controls.
- Do not focus a disabled textarea.
- Preserve existing draft and submission behavior.

## Risks
A composer click handler can interfere with other controls or move focus from an active control. Preserve their existing behavior.

## Acceptance criteria
- Clicking the hint and blank composer areas focuses the textarea in both Web UIs.
- Interactive controls continue to work independently.
- A disabled textarea does not receive focus.
- Text selection, draft handling and keyboard submission remain unchanged.
- Relevant automated browser tests and the Release build pass.
