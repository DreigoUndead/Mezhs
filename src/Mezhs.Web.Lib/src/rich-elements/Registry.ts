import { trustedControls } from "./Registry.generated";
import type { TrustedRichControl } from "./Registration";

// Generated imports remain static. The server supplies symbolic names only.
const controls = new Map<string, TrustedRichControl>();
for (const control of trustedControls) {
  if (controls.has(control.name)) throw new Error("Duplicate trusted Rich UI control: " + control.name);
  controls.set(control.name, control);
}
export function getTrustedControl(name: string, kind: string): TrustedRichControl | undefined {
  const control = controls.get(name);
  return control?.kind === kind ? control : undefined;
}
