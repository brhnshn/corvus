import { AssistantChoices, type Preset } from '../../Setup/AssistantChoices';
import { useEffect, useState } from 'react';
import { Plug, Plus, RefreshCw } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { Modal } from '../../../components/ui/Modal';
import { mcp, type Connection, type Grant, type McpData } from '../../../api/mcp';
import { useI18n } from '../../../i18n';
import { ClientSetup, TokenModal } from './ClientSetup';
import { GrantForm } from './GrantForm';
import { ReviewPanel } from './ReviewPanel';

export function McpTab({ onEditing }: { onEditing?: (value: boolean) => void } = {}) {
  const { t, language } = useI18n();
  const [data, setData] = useState<McpData>();
  const [preset, selectPreset] = useState<Preset>('advanced');
  const [editing, edit] = useState<Connection | 'new'>();
  const [revoking, revoke] = useState<Connection>();
  const [token, show] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(true);
  const [reload, refresh] = useState(0);

  // Let the setup wizard defer navigation while a one-time token could be lost.
  useEffect(() => {
    onEditing?.(Boolean(editing || revoking || token));
    return () => onEditing?.(false);
  }, [editing, revoking, token, onEditing]);

  useEffect(() => {
    let active = true;
    mcp.load().then(result => {
      if (active) setData(result);
    }).catch(err => {
      if (active) setError(String(err));
    }).finally(() => {
      if (active) setBusy(false);
    });
    return () => { active = false; };
  }, [reload]);

  async function run(action?: () => Promise<unknown>) {
    if (busy) return;
    setBusy(true);
    setError('');
    try {
      await action?.();
      refresh(n => n + 1);
    } catch (err) {
      setError(String(err));
      setBusy(false);
    } finally {
      revoke(undefined);
    }
  }

  function save(grant: Grant) {
    void run(async () => {
      if (editing === 'new') show((await mcp.create(grant)).token);
      else if (editing) show((await mcp.update(editing, grant)).token);
      edit(undefined);
    });
  }

  const compact = !!onEditing && data && !editing && !token && !data.connections.some(c => !c.revoked && Date.parse(c.expiresAt) > data.loadedAt);
  return <div className="space-y-4 text-[var(--text-primary)]">
    {compact ? <AssistantChoices busy={busy} pick={key => { selectPreset(key); edit('new'); }} /> :
    <section className="card p-4 sm:p-6 space-y-4">
      <div className="flex flex-wrap gap-3 items-center">
        <div className="flex-1 min-w-48">
          <h2 className="flex gap-2 items-center text-sm font-semibold"><Plug size={16} />{t('mcp.title')}</h2>
          <p className="mt-1 text-xs text-[var(--text-secondary)]">{t('mcp.intro')}</p>
        </div>
        <Button size="sm" disabled={busy} icon={<RefreshCw size={14} className={busy ? 'animate-spin' : ''} />}
          onClick={() => run()}>{t('common.refresh')}</Button>
        {data && !editing && <Button variant="primary" size="sm" disabled={busy} icon={<Plus size={15} />}
          onClick={() => { selectPreset('advanced'); edit('new'); }}>{t('mcp.create')}</Button>}
      </div>
      {error && <p className="text-xs text-[var(--status-down)] break-words" role="alert">{error} {!data && t('mcp.needAuth')}</p>}
      {data && !editing && <div className="text-xs divide-y divide-[var(--border-hairline)]">
        {!data.connections.length && <p className="p-3 rounded-lg bg-[var(--bg-subtle)]">{t('mcp.empty')}</p>}
        {data.connections.map(item => <div key={item.id} className="flex flex-wrap items-center gap-2 py-3">
          <div className="mr-auto space-y-1 break-all">
            <strong>{item.name}</strong> · {item.owner}
            <p className="text-[var(--text-secondary)]">{t('mcp.expires')} {new Date(item.expiresAt).toLocaleString(language)} · {' '}
              {item.fullAccess ? t('mcp.full') : t('mcp.selected', { count: item.permissions.length })}</p>
          </div>
          {item.revoked ? t('mcp.revoked') : <>
            {Date.parse(item.expiresAt) <= data.loadedAt && t('mcp.expired')}
            <Button size="sm" disabled={busy} onClick={() => edit(item)}>{t('mcp.edit')}</Button>
            <Button variant="danger" size="sm" disabled={busy} onClick={() => revoke(item)}>{t('mcp.revoke')}</Button>
          </>}
        </div>)}
      </div>}
    </section>}
    {data && editing && <GrantForm data={data} wizard={!!onEditing} preset={editing === 'new' ? preset : undefined} current={editing === 'new' ? undefined : editing}
      save={save} close={() => edit(undefined)} busy={busy} />}
    {data && !editing && !compact && <ReviewPanel data={data} busy={busy} decide={(id, action) => run(() => mcp.decide(id, action))} />}
    {!compact && <ClientSetup />}
    {token && <TokenModal token={token} close={() => show('')} />}
    {revoking && <Modal isOpen title={t('mcp.confirm', { name: revoking.name })} onClose={() => revoke(undefined)}>
      <div className="flex flex-wrap justify-end gap-2">
        <Button onClick={() => revoke(undefined)}>{t('common.cancel')}</Button>
        <Button variant="danger" disabled={busy} onClick={() => run(() => mcp.revoke(revoking.id))}>{t('mcp.revoke')}</Button>
      </div>
    </Modal>}
  </div>;
}
