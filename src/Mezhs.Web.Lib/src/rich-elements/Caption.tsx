import { elementControl } from "./Registration";
import type { RichProps } from "./Element";
export const captionComponent = ({ children }: RichProps) => <span className="rich-caption">{children}</span>;

export const richControl = elementControl("caption", captionComponent);
