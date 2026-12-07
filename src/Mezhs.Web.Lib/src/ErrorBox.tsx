export function ErrorBox({ error, onRetry, retryDisabled }: {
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
