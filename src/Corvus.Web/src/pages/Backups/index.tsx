import { useCallback, useState } from 'react';
import { useActiveSystem } from '../../hooks/useActiveSystem';
import { getActiveSystemId } from '../../hooks/activeSystemStore';
import { useAccess } from '../../hooks/useCapabilities';
import { useLoadEffect } from '../../hooks/useLoadEffect';
import { useI18n } from '../../i18n';
import { formatBytes } from '../../utils/format';

type Snapshot = { id: string; createdUtc: string; bytes: number; sha256: string; recovery: boolean };
type Policy = { intervalHours: number; keep: number };
type View = { enabled: boolean; items: Snapshot[]; pending?: string; outcome?: string; policy: Policy };
const field = 'mt-1 w-full rounded border border-[var(--border-hairline)] bg-[var(--bg-canvas)] p-2 text-base';
const panel = 'min-w-0 space-y-3 rounded-lg border border-[var(--border-hairline)] bg-[var(--bg-card)] p-4';
const local = () => getActiveSystemId() === 'local-host';

export function BackupsPage() {
  const { systemId } = useActiveSystem();
  const { admin } = useAccess();
  const { t } = useI18n();
  if (!admin || systemId !== 'local-host') return <p role="alert">{t('backupCenter.local')}</p>;
  return <Center />;
}

function Center() {
  const { t } = useI18n();
  const [view, setView] = useState<View>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<number>();
  const [verified, setVerified] = useState('');
  const [selected, setSelected] = useState('');
  const [confirmation, setConfirmation] = useState('');
  const [accepted, setAccepted] = useState(false);

  const request = useCallback(async (method: string, path = '', body?: object, signal?: AbortSignal) => {
    if (!local()) return;
    setError(undefined);
    setBusy(true);
    setVerified('');
    try {
      const res = await fetch('/api/v1/backups' + path, {
        method, cache: 'no-store', credentials: 'include', redirect: 'error', signal,
        headers: { 'X-System-Id': 'local-host', 'Content-Type': 'application/json' },
        body: body ? JSON.stringify(body) : undefined
      });
      if (!local() || signal?.aborted) return;
      if (!res.ok) {
        if (res.status === 401) window.dispatchEvent(new CustomEvent('corvus_unauthorized'));
        setError(res.status);
        return;
      }
      if (path.endsWith('/download')) {
        const file = await res.blob();
        if (!local()) return;
        const link = document.createElement('a');
        link.href = URL.createObjectURL(file);
        link.download = 'corvus-' + path.split('/')[1] + '.db';
        link.click();
        window.setTimeout(() => URL.revokeObjectURL(link.href), 60000);
      } else if (path.endsWith('/verify')) {
        const snapshot: Snapshot = await res.json();
        if (snapshot.id !== path.split('/')[1]) throw new Error();
        setVerified(snapshot.id);
      } else {
        const data: View = await res.json();
        if (!signal?.aborted && local()) {
          setView(data);
          setSelected('');
        }
      }
    } catch {
      if (!signal?.aborted) setError(500);
    } finally {
      if (!signal?.aborted) setBusy(false);
    }
  }, []);
  useLoadEffect(useCallback(() => {
    const controller = new AbortController();
    void request('GET', '', undefined, controller.signal);
    return () => controller.abort();
  }, [request]));

  return <section className="grid min-w-0 gap-4 text-sm text-[var(--cloud-100)]">
    <header className="flex flex-wrap items-center justify-between gap-3">
      <h1 className="text-xl font-semibold">{t('backupCenter.title')}</h1>
      <div className="flex flex-wrap gap-2">
        <button className="btn" disabled={busy} onClick={() => request('GET')}>{t('common.refresh')}</button>
        {view?.enabled && <button className="btn btn-cloud" disabled={busy || !!view.pending} onClick={() => request('POST')}>{t('backupCenter.capture')}</button>}
      </div>
    </header>
    {busy && <p role="status">{t('common.loading')}</p>}
    {error && <p role="alert" className="text-[var(--status-down)]">{t(error === 403 ? 'backupCenter.local' : error === 422 ? 'backupCenter.invalid'
      : error === 429 ? 'backupCenter.busy' : 'backupCenter.error')}</p>}
    {view && !view.enabled && <p>{t('backupCenter.disabled')}</p>}
    {view?.enabled && <>
      <p className="text-[var(--status-warn)]">{t('backupCenter.private')}</p>
      {view.pending ? <div className={panel}>
        <p className="text-[var(--status-warn)]">{t('backupCenter.pending')}</p>
        <code className="block break-all">{view.pending}</code>
        <button className="btn" disabled={busy} onClick={() => request('DELETE', '/pending')}>{t('backupCenter.cancel')}</button>
      </div> : <>
        {view.outcome && <p role="status">{t(view.outcome === 'restored' ? 'backupCenter.restored' : 'backupCenter.rollback')}</p>}
        <form className={panel} key={JSON.stringify(view.policy)} onSubmit={event => {
          event.preventDefault();
          const data = new FormData(event.currentTarget);
          void request('PUT', '/policy', { intervalHours: Number(data.get('hours')), keep: Number(data.get('keep')) });
        }}>
          <h2 className="font-semibold">{t('backupCenter.schedule')}</h2>
          <div className="grid gap-3 sm:grid-cols-2">
            <label>{t('backupCenter.hours')}<input className={field} type="number" name="hours" required min="0" max="720" defaultValue={view.policy.intervalHours} /></label>
            <label>{t('backupCenter.keep')}<input className={field} type="number" name="keep" required min="1" max="100" defaultValue={view.policy.keep} /></label>
          </div>
          <p className="text-[var(--status-warn)]">{t('backupCenter.trim')}</p>
          <button disabled={busy} className="btn btn-cloud">{t('common.save')}</button>
        </form>
      </>}
      {!view.items.length && <p>{t('backupCenter.empty')}</p>}
      {view.items.map(item => <article key={item.id} className={panel}>
        <h2 className="font-semibold">{new Date(item.createdUtc).toLocaleString()} · {formatBytes(item.bytes)} {item.recovery && t('backupCenter.recovery')}</h2>
        <code className="block break-all text-xs text-[var(--text-secondary)]">SHA-256 · {item.sha256}</code>
        <div className="flex flex-wrap gap-2">
          <button className="btn" disabled={busy} onClick={() => request('POST', '/' + item.id + '/verify')}>{t('backupCenter.verify')}</button>
          <button className="btn" disabled={busy} onClick={() => request('GET', '/' + item.id + '/download')}>{t('backupCenter.download')}</button>
          {!view.pending && selected !== item.id && <button className="btn" disabled={busy} onClick={() => {
            setSelected(item.id); setAccepted(false); setConfirmation('');
          }}>{t('backupCenter.restore')}</button>}
        </div>
        {verified === item.id && <p role="status">{t('backupCenter.verified')}</p>}
        {selected === item.id && !view.pending && <div className="grid gap-3">
          <p className="text-[var(--status-down)]">{t('backupCenter.warning')}</p>
          <label>{t('backupCenter.type')}<code className="block break-all select-all">RESTORE {item.id}</code>
            <input className={field} value={confirmation} autoComplete="off" onChange={e => setConfirmation(e.target.value)} /></label>
          <label><input type="checkbox" checked={accepted} onChange={e => setAccepted(e.target.checked)} /> {t('backupCenter.accept')}</label>
          <div className="flex flex-wrap gap-2">
            <button disabled={busy || !accepted || confirmation !== 'RESTORE ' + item.id} className="btn btn-danger"
              onClick={() => request('POST', '/' + item.id + '/restore', { confirmation, acceptDataLoss: accepted })}>{t('backupCenter.stage')}</button>
            <button className="btn" disabled={busy} onClick={() => setSelected('')}>{t('common.cancel')}</button>
          </div>
        </div>}
      </article>)}
    </>}
  </section>;
}
