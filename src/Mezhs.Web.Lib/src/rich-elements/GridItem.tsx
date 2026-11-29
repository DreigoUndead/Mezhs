import { elementControl } from "./Registration";
import type { RichProps } from "./Element";
export const gridItemComponent = ({ children }: RichProps) => <div className="rich-grid-item">{children}</div>;

export const richControl = elementControl("grid-item", gridItemComponent);
