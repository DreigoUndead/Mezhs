import { elementControl } from "./Registration";
import type { RichProps } from "./Element";
import { layout } from "./Style";
export const rowComponent = ({ children, ...props }: RichProps) => <div className="rich-row" style={layout(props)}>{children}</div>;

export const richControl = elementControl("row", rowComponent);
