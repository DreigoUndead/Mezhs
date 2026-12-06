import { useContext } from "react";
import { RichMessageDataContext } from "../RichMessageDataContext";
import { elementControl } from "./Registration";
import type { RichProps } from "./Element";
import { read } from "./Style";

export function Cite(props: RichProps) {
  const data = useContext(RichMessageDataContext);
  const hasRef = Object.prototype.hasOwnProperty.call(props, "data-mezhs-ref");
  const hasRefs = Object.prototype.hasOwnProperty.call(props, "data-mezhs-refs");
  let refs: unknown[] = [];
  if (hasRef && !hasRefs) refs = [read(props, "ref")];
  if (hasRefs && !hasRef) {
    const value = read(props, "refs");
    if (value.startsWith("json:")) {
      try {
        const parsed: unknown = JSON.parse(decodeURIComponent(value.slice(5)));
        if (Array.isArray(parsed)) refs = parsed;
      } catch {
        // Invalid reference data retains the unavailable indicator.
      }
    }
  }
  if (!refs.length) refs = [null];

  const record = (value: unknown) => value !== null && typeof value === "object" && !Array.isArray(value)
    ? value as Record<string, unknown> : undefined;
  const validIndex = (value: unknown): value is number =>
    typeof value === "number" && Number.isSafeInteger(value) && value >= 0;
  const wanted = new Set(refs.filter((id): id is string => typeof id === "string" && id.length > 0 && id.length <= 128));
  const sources = new Map<string, { url: string; title: string; rawTitle: unknown } | null>();
  const groups = record(data)?.search_result_groups;
  if (Array.isArray(groups)) {
    for (const group of groups) {
      const entries = record(group)?.entries;
      if (!Array.isArray(entries)) continue;
      for (const item of entries) {
        const entry = record(item);
        const ref = record(entry?.ref_id);
        if (!entry || !ref || !validIndex(ref.turn_index) || !validIndex(ref.ref_index) ||
          typeof ref.ref_type !== "string" || !ref.ref_type || /[^a-z]/.test(ref.ref_type)) continue;
        const id = "turn" + ref.turn_index + ref.ref_type + ref.ref_index;
        if (!wanted.has(id)) continue;

        const { url, title } = entry;
        let source: { url: string; title: string; rawTitle: unknown } | null = null;
        if (typeof url === "string" && url.length <= 2048 && !/[\s\\\u0000-\u001f\u007f-\u009f]/.test(url) &&
          (title === undefined || typeof title === "string" && title.length <= 512)) {
          const authority = /^https?:\/\/([^/?#]+)/i.exec(url)?.[1];
          if (authority && !authority.includes("@")) {
            try {
              const parsed = new URL(url);
              if ((parsed.protocol === "http:" || parsed.protocol === "https:") && parsed.host &&
                !parsed.username && !parsed.password) {
                source = { url, title: title || parsed.host, rawTitle: title };
              }
            } catch {
              // Invalid URL cannot become a link.
            }
          }
        }
        if (sources.has(id)) {
          const previous = sources.get(id);
          if (!previous || !source || previous.url !== source.url || previous.rawTitle !== source.rawTitle) source = null;
        }
        sources.set(id, source);
      }
    }
  }

  return <>{refs.map((id, index) => {
    const source = typeof id === "string" ? sources.get(id) : null;
    return source
      ? <a key={index} className="rich-citation-link" href={source.url} target="_blank" rel="noopener noreferrer">{source.title}</a>
      : <span key={index} className="rich-citation-unavailable" role="note"
          title="Source reference unavailable in this MEŽS transcript">[source unavailable]</span>;
  })}</>;
}

export const richControl = elementControl("Cite", Cite);
