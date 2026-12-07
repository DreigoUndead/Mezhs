export function WarningBox({ warning }: { warning: string }) {
  return <p className="message-warning" role="status">{warning}</p>;
}
