import { useEffect, useRef, useState } from "react";
import { apiJson } from "@mezhs/web-lib";

type HistoryEntry = {
  id: number;
  messageId?: string;
  method: string;
  route: string;
  startedAt: string;
  durationMs?: number;
  status?: number;
  outcome?: string;
  fromCache?: boolean;
  validation?: string;
  responseShape?: string;
  requestSummary?: string;
  responseSummary?: string;
  mediaType?: string;
};

type HistoryPage = {
  requests: HistoryEntry[];
  nextBefore?: number;
  gaps: { connectionId: string; from: string; through: string }[];
};

function displayTime(value: string) {
  return new Date(value).toLocaleString();
}

export function RequestHistory({ chatId, connectionId }: { chatId: string; connectionId: string }) {
  const [open, setOpen] = useState(false);
  const [scope, setScope] = useState("chat");
  const [assets, setAssets] = useState(false);
  const [page, setPage] = useState<HistoryPage>();
  const [busy, setBusy] = useState(false);
  const [failed, setFailed] = useState(false);
  const pending = useRef<AbortController | null>(null);
  const target = scope === "connection" && connectionId ? { connectionId } : { chatId };

  function load(before?: number) {
    pending.current?.abort();
    const request = new AbortController();
    pending.current = request;
    const query = new URLSearchParams({ ...(target.connectionId ? { connectionId: target.connectionId } : { chatId }),
      includeAssets: String(assets) });
    if (before !== undefined) query.set("before", String(before));
    setBusy(true);
    setFailed(false);
    void apiJson<HistoryPage>("", `/v1/integration-requests?${query}`, { signal: request.signal })
      .then(result => {
        if (request.signal.aborted) return;
        setPage(previous => before !== undefined && previous
          ? { ...result, requests: [...previous.requests, ...result.requests] }
          : result);
      })
      .catch(() => { if (!request.signal.aborted) setFailed(true); })
      .finally(() => { if (!request.signal.aborted) setBusy(false); });
  }

  useEffect(() => {
    if (!open) return;
    setPage(undefined);
    load();
    return () => pending.current?.abort();
  }, [open, scope, assets, chatId, scope === "connection" ? connectionId : ""]);

  return (
    <details className="agent-execution-details" onToggle={event => setOpen(event.currentTarget.open)}>
      <summary>Request history</summary>
      <div className="agent-execution-list">
        <div className="agent-header-actions request-history-controls">
          <label>Scope <select value={scope} onChange={event => setScope(event.target.value)}>
            <option value="chat">This chat</option>
            <option value="connection" disabled={!connectionId}>This connection</option>
          </select></label>
          <label><input type="checkbox" checked={assets} onChange={event => setAssets(event.target.checked)} /> Include page assets</label>
          <button type="button" className="agent-secondary" onClick={() => load()} disabled={busy}>Refresh</button>
        </div>
        {page?.gaps.map(gap => (
          <p role="status" key={`${gap.connectionId}-${gap.from}-${gap.through}`}>
            Request history may be incomplete for {gap.connectionId} from {displayTime(gap.from)} to {displayTime(gap.through)}.
          </p>
        ))}
        {page?.requests.map(request => (
          <article className="agent-execution-row" key={request.id}>
            <div className="agent-execution-topline">
              <strong>{request.method} {request.route}</strong>
              {request.status != null && <span>HTTP {request.status}</span>}
              {request.outcome && <span>{request.outcome.replace(/_/g, " ")}</span>}
              {request.durationMs != null && <span>{request.durationMs} ms</span>}
              <time dateTime={request.startedAt}>{displayTime(request.startedAt)}</time>
            </div>
            {(request.validation || request.responseShape || request.mediaType || request.fromCache) &&
              <small>{[request.validation, request.responseShape, request.mediaType, request.fromCache ? "cached" : null]
                .filter(Boolean).join(" · ")}</small>}
            {request.requestSummary && <small>{request.requestSummary}</small>}
            {request.responseSummary && <small>Response · {request.responseSummary}</small>}
            {request.messageId && <small>Message {request.messageId}</small>}
          </article>
        ))}
        {busy && <p role="status">Loading requests…</p>}
        {failed && <p role="alert">Could not load request history.</p>}
        {!busy && !failed && page?.requests.length === 0 && <p>No requests recorded for this scope.</p>}
        {page?.nextBefore != null && <button type="button" className="agent-secondary" disabled={busy}
          onClick={() => load(page.nextBefore)}>Older requests</button>}
      </div>
    </details>
  );
}
