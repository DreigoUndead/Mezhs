import { createElement } from "react";
import type { ComponentType, ReactNode } from "react";
import type { RichProps } from "./Element";

// Each trusted component exports one declaration. The generated manifest imports
// only this fixed, repository-owned directory, never model-supplied module paths.
export type TrustedRichControl = Readonly<{
  name: string;
  kind: "element" | "raw" | "literal";
  render: (source: string, attributes: Record<string, string>, children: ReactNode) => ReactNode;
}>;

export function elementControl(name: string, component: ComponentType<RichProps>): TrustedRichControl {
  return {
    name, kind: "element",
    render: (_source, attributes, children) => {
      const props: RichProps = {};
      for (const [key, value] of Object.entries(attributes))
        props["data-mezhs-" + key] = value;
      return createElement(component, props, children);
    },
  };
}

export function rawControl(name: string,
  factory: (source: string, attributes: Record<string, string>) => ReactNode): TrustedRichControl {
  return { name, kind: "raw", render: (source, attributes) => factory(source, attributes) };
}

export function literalControl(name: string, factory: (source: string) => ReactNode): TrustedRichControl {
  return { name, kind: "literal", render: source => factory(source) };
}
