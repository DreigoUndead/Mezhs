import { FormEvent, KeyboardEvent, ReactNode, useRef } from "react";
import type { ApiFile, ChatMessage } from "./providers/contracts";
import { MarkdownContent } from "./MarkdownContent";
import { ConversationViewport } from "./ConversationViewport";
import { useAutoResizeTextArea } from "./useAutoResizeTextArea";
import { useConversationDraftValue, type ConversationDraftStore } from "./useConversationDrafts";

export type ChatSurfaceMessage = Pick<
  ChatMessage,
  "messageId" | "connectionId" | "role" | "origin" | "content" | "status" | "createdAt" | "error" |
  "activity" | "activityDetail" | "analysis" | "activityAt" | "activityHistory" | "model" | "parentMessageId" | "document"
> & {
  files?: ApiFile[];
};

export type ChatTranscriptProps = {
  messages: ChatSurfaceMessage[];
  apiBaseUrl?: string;
  busy?: boolean;
  busyLabel?: string;
  emptyState?: ReactNode;
  getAuthorLabel?: (message: ChatSurfaceMessage) => string;
  getAvatarLabel?: (message: ChatSurfaceMessage) => string;
  renderMessageFooter?: (message: ChatSurfaceMessage) => ReactNode;
  onReplay?: (messageId: string) => void;
  replayDisabled?: boolean;
  autoScroll?: boolean;
  autoScrollResetKey?: string;
  revisionItems?: readonly unknown[];
  historyReady?: boolean;
};

const terminalStatuses = new Set(["Completed", "Failed", "Cancelled"]);

function formatBytes(value: number) {
  if (value < 1024) return `${value} B`;
  if (value < 1024 * 1024) return `${(value / 1024).toFixed(1)} KB`;
  return `${(value / (1024 * 1024)).toFixed(1)} MB`;
}

function defaultAuthorLabel(message: ChatSurfaceMessage) {
  return message.role === "assistant" ? "Assistant" : "You";
}

function defaultAvatarLabel(message: ChatSurfaceMessage) {
  return message.role === "assistant" ? "M" : "YOU";
}

// A returned model may be provider-confirmed or the integration's selected
// model. Compare only explicit non-default selections against their own reply.
export function returnedModelMismatch(
  message: ChatSurfaceMessage,
  messages: ChatSurfaceMessage[],
): string | null {
  if (message.role !== "assistant" || !message.model || !message.parentMessageId)
    return null;
  const request = messages.find((candidate) =>
    candidate.messageId === message.parentMessageId &&
    candidate.role === "user" &&
    candidate.connectionId === message.connectionId);
  const selected = request?.model?.trim();
  const returned = message.model.trim();
  if (!selected || selected.toLowerCase() === "default" ||
      !returned || selected.toLowerCase() === returned.toLowerCase())
    return null;
  return `Model mismatch: requested ${selected}; integration returned ${returned}.`;
}

export function modelActivityLabel(activity?: string | null, detail?: string | null) {
  const explicit = detail?.trim();
  if (explicit) return explicit;

  switch (activity?.trim().toLocaleLowerCase()) {
    case "submitting": return "Submitting prompt…";
    case "waiting": return "Waiting for model activity…";
    case "thinking": return "Model is thinking…";
    case "responding": return "Model is responding…";
    case "completed": return "Model response received.";
    case "active": return "Model activity observed…";
    case "retrying": return "Retrying model turn…";
    case "rate-limited": return "Model state check is rate limited…";
    default: return "Waiting for model…";
  }
}

export function ChatMessageError({ error, onRetry, retryDisabled }: {
  error: string;
  onRetry?: () => void;
  retryDisabled?: boolean;
}) {
  const [firstLine, ...detailLines] = error.split(/\r\n?|\n/);
  return (
    <div className="message-error">
      <details>
        <summary>{firstLine.trim() ? firstLine : "Message error"}</summary>
        {detailLines.length > 0 && <div className="message-error-detail">{detailLines.join("\n")}</div>}
      </details>
      {onRetry && <button type="button" className="message-retry" onClick={onRetry} disabled={retryDisabled}>Retry</button>}
    </div>
  );
}

export function ChatTranscript({
  messages,
  apiBaseUrl = "",
  busy = false,
  busyLabel,
  emptyState,
  getAuthorLabel = defaultAuthorLabel,
  getAvatarLabel = defaultAvatarLabel,
  renderMessageFooter,
  onReplay,
  replayDisabled = false,
  autoScroll = false,
  autoScrollResetKey,
  revisionItems,
  historyReady = true,
}: ChatTranscriptProps) {
  const apiBase = apiBaseUrl.replace(/\/$/, "");
  const activeMessage = [...messages].reverse().find((message) =>
    message.role === "user" && !terminalStatuses.has(message.status));
  const resolvedBusyLabel = busyLabel ??
    modelActivityLabel(activeMessage?.activity, activeMessage?.activityDetail);
  return (
    <ConversationViewport conversationKey={autoScrollResetKey ?? "transcript"} messages={messages} revisionItems={revisionItems} historyReady={historyReady} busy={busy} empty={messages.length === 0} enabled={autoScroll}>
      {messages.length === 0 ? (emptyState ?? <div className="shared-chat-empty">No messages yet.</div>) : messages.map((message) => (
        <article key={message.messageId} className={`message ${message.role}`}>
          <div className="message-avatar">{getAvatarLabel(message)}</div>
          <div className="message-body">
            <div className="message-meta">
              <strong>{getAuthorLabel(message)}</strong>
              <span>{new Date(message.createdAt).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" })}</span>
              {message.model && <span className="message-model"
                title={message.role === "assistant"
                  ? "Model returned by integration; may be the current/selected model rather than provider-confirmed execution."
                  : "Requested model ID"}>
                {message.role === "assistant" ? "Returned: " : "Requested: "}{message.model}
              </span>}
              {returnedModelMismatch(message, messages) && (
                <span className="message-model-warning" role="status">{returnedModelMismatch(message, messages)}</span>
              )}
              {message.status !== "Completed" && (
                <span className={`message-status ${message.status.toLowerCase()}`}>{message.status}</span>
              )}
            </div>
            {message.content && <div className="message-content"><MarkdownContent content={message.content} document={message.document} verbatim={message.role === "user" && !["agent-runtime", "command-result"].includes(message.origin.toLowerCase())} /></div>}
            {(message.files?.length ?? 0) > 0 && (
              <div className="message-files">
                {message.files!.map((file) => file.contentType.startsWith("image/") ? (
                  <a className="message-image" key={file.fileId} href={`${apiBase}${file.contentUrl}`} target="_blank" rel="noreferrer">
                    <img src={`${apiBase}${file.contentUrl}`} alt={file.name} />
                    <span>{file.name}<small>{formatBytes(file.size)}</small></span>
                  </a>
                ) : (
                  <a className="message-file" key={file.fileId} href={`${apiBase}${file.downloadUrl}`}>
                    <b>FILE</b><span>{file.name}<small>{formatBytes(file.size)}</small></span><i>Download</i>
                  </a>
                ))}
              </div>
            )}
            {message.activityHistory?.filter((activity) => activity.state === "warning" && activity.detail)
              .map((activity) => <p key={activity.at} className="message-warning" role="status">{activity.detail}</p>)}
            {message.error && <ChatMessageError error={message.error}
              onRetry={onReplay && message.role === "user" && terminalStatuses.has(message.status)
                ? () => onReplay(message.messageId) : undefined}
              retryDisabled={replayDisabled} />}
            {message.analysis && (
              <details className="message-analysis">
                <summary>Model analysis</summary>
                <pre>{message.analysis}</pre>
              </details>
            )}
            {renderMessageFooter?.(message)}
            {onReplay && !message.error && message.role === "user" && terminalStatuses.has(message.status) && (
              <button className="replay" onClick={() => onReplay(message.messageId)} disabled={replayDisabled}>Replay request</button>
            )}
          </div>
        </article>
      ))}
      {busy && messages.length > 0 && <div className="thinking"><i /><i /><i /><span>{resolvedBusyLabel}</span></div>}
    </ConversationViewport>
  );
}

export type ChatComposerProps = {
  value: string;
  onChange: (value: string) => void;
  onSubmit: () => void | Promise<void>;
  placeholder: string;
  disabled?: boolean;
  busy?: boolean;
  notice?: string | null;
  onDismissNotice?: () => void;
  hint?: string;
  disclaimer?: string;
  leadingActions?: ReactNode;
  topContent?: ReactNode;
  sideControls?: ReactNode;
};

export function ChatComposer({
  value,
  onChange,
  onSubmit,
  placeholder,
  disabled = false,
  busy = false,
  notice,
  onDismissNotice,
  hint = "Enter to send / Shift + Enter for a new line",
  disclaimer,
  leadingActions,
  topContent,
  sideControls,
}: ChatComposerProps) {
  const textareaRef = useRef<HTMLTextAreaElement>(null);
  useAutoResizeTextArea(textareaRef, value);

  function submit(event?: FormEvent) {
    event?.preventDefault();
    if (disabled || busy || !value.trim()) return;
    void onSubmit();
  }

  function handleKey(event: KeyboardEvent<HTMLTextAreaElement>) {
    if (event.key === "Enter" && !event.shiftKey) {
      event.preventDefault();
      submit();
    }
  }

  return (
    <footer className="composer-wrap">
      {notice && (
        <div className="notice">
          <span>{notice}</span>
          {onDismissNotice && <button type="button" onClick={onDismissNotice} aria-label="Dismiss">x</button>}
        </div>
      )}
      {topContent && <div className="composer-top-content">{topContent}</div>}
      <form className={sideControls ? "composer composer-with-side-controls" : "composer"} onSubmit={submit}>
        <textarea
          ref={textareaRef}
          value={value}
          onChange={(event) => onChange(event.target.value)}
          onKeyDown={handleKey}
          placeholder={placeholder}
          rows={1}
          disabled={disabled || busy}
          aria-label="Message"
        />
        {sideControls && <div className="composer-side-controls">{sideControls}</div>}
        <div className="composer-actions">
          {leadingActions}
          <span>{hint}</span>
          <button
            className="send"
            type="submit"
            disabled={disabled || busy || !value.trim()}
            aria-label="Send message"
          >
            <svg viewBox="0 0 20 20" aria-hidden="true">
              <path d="M10 16V4m0 0L5.5 8.5M10 4l4.5 4.5" />
            </svg>
          </button>
        </div>
      </form>
      {disclaimer && <small className="disclaimer">{disclaimer}</small>}
    </footer>
  );
}

export type DraftChatComposerProps = Omit<ChatComposerProps, "value" | "onChange"> & {
  draftStore: ConversationDraftStore;
  draftKey: string;
};

export function DraftChatComposer({ draftStore, draftKey, ...props }: DraftChatComposerProps) {
  const draft = useConversationDraftValue(draftStore, draftKey);
  return <ChatComposer {...props} value={draft} onChange={(value) => draftStore.setDraft(draftKey, value)} />;
}
