import { literalControl } from "./Registration";

// Escaped source is display data. It has no executable capability in the browser.
export const richControl = literalControl("escape", source =>
  <span className="rich-escape">{source}</span>);
