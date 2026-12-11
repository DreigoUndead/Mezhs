# Design

## Structural changes

File: src/Mezhs.Web.Lib/src/ChatSurface.tsx

Add: export function focusComposerTextarea(event: MouseEvent<HTMLFormElement>): void // Give focus to the textarea when the user clicks non-interactive content.

Mod: ChatComposer // Connect the existing composer form to the shared handler.

File: src/Mezhs.Web.Lib/src/MezhsChatApp.tsx

Mod: MezhsChatApp // Connect the ordinary composer form to the same handler.

Files: tests/rich-model-ui-browser.test.cjs and tests/agent-status-unread-browser.test.cjs

Add: Composer focus regression cases // Verify the ordinary Web composer in the first test and the actual Agent Web composer in the second test. Preserve control behavior.

## Logical flow

```typescript
function focusComposerTextarea(event: MouseEvent<HTMLFormElement>) {
  // Ignore clicks on interactive elements and their descendants.
  // Find the message textarea in the current form.
  // If the textarea is enabled, give it focus.
}
```

Both composer forms use this handler as onClick. Do not prevent default events or change submission, draft state, or layout.

## Change summary

- Affected files: Two shared Web library source files and relevant browser tests.
- Added elements: One shared focus handler and regression tests.
- Modified elements: Two existing composer forms.
- Removed elements: None.

Verification: Check hint and blank-area focus, native textarea editing, independent controls and disabled input. Run relevant browser tests and the Release build.
