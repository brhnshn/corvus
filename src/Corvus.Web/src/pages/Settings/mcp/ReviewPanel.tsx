import { Button } from '../../../components/ui/Button';
import { useI18n } from '../../../i18n';
import type { McpData } from '../../../api/mcp';

interface Props {
  data: McpData;
  busy: boolean;
  decide: (id: string, action: 'approve' | 'deny') => void;
}

export function ReviewPanel({ data, busy, decide }: Props) {
  const { t, language } = useI18n();
  const name = (id: string) => data.connections.find(connection => connection.id === id)?.name ?? id;
  return <>
    <section className="card p-4 text-xs space-y-3">
      <h3 className="font-semibold text-sm">{t('mcp.pending')} · {data.approvals.length}</h3>
      <p className="text-[var(--text-secondary)]">{t(data.approvals.length ? 'mcp.verify' : 'mcp.noRequests')}</p>
      {data.approvals.map(item => <article key={item.id} className="border-t border-[var(--border-hairline)] pt-3 space-y-2 break-all">
        <strong>{name(item.connectionId)} · {item.operation}</strong>
        <p>{item.systemId} {item.resourceId} · {t('mcp.expires')} {new Date(item.expiresAt).toLocaleString(language)}</p>
        <p>{item.preview}</p>
        <code className="block">approvalId · {item.id}</code>
        <code className="block text-[var(--text-secondary)]">{item.digest}</code>
        <div className="flex flex-wrap gap-2">
          <Button size="sm" disabled={busy} onClick={() => decide(item.id, 'deny')}>{t('mcp.deny')}</Button>
          <Button size="sm" variant="primary" disabled={busy || Date.parse(item.expiresAt) <= data.loadedAt}
            onClick={() => decide(item.id, 'approve')}>{t('mcp.approve')}</Button>
        </div>
      </article>)}
    </section>
    <details className="card p-4 text-xs">
      <summary className="cursor-pointer font-semibold">{t('mcp.audit')} · {data.audit.length}</summary>
      <div className="max-h-80 overflow-y-auto divide-y divide-[var(--border-hairline)]">
        {data.audit.map((entry, index) => <div key={index} className="grid sm:grid-cols-3 gap-1 py-3 break-all">
          <span>{new Date(entry.timestamp).toLocaleString(language)} · {entry.owner}</span>
          <span>{name(entry.connectionId)} · {entry.systemId}</span>
          <span>{entry.operation} · <strong>{entry.result}</strong></span>
        </div>)}
      </div>
    </details>
  </>;
}
