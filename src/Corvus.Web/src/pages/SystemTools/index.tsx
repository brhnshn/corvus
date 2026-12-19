import '../../components/ui/managedControls.css';
import { useEffect, useState } from 'react';
import { Clock3, Cpu, HardDrive, RefreshCw, Search } from 'lucide-react';
import { fetchJson } from '../../api/http';
import { getActiveSystemId } from '../../hooks/activeSystemStore';
import { useActiveSystem } from '../../hooks/useActiveSystem';
import { useAccess } from '../../hooks/useCapabilities';
import { useI18n } from '../../i18n';
import { formatBytes } from '../../utils/format';

const tabs = { processes: Cpu, storage: HardDrive, jobs: Clock3 };
type Kind = keyof typeof tabs;
interface Inventory {
  systemId: string;
  partial: boolean;
  processes: { pid: number; name: string; user: string; cpu: number; ram: number; identity?: string }[];
  disks: { device: string; type: string; mount: string; total: number; used: number; available: number }[];
  jobs: { name: string; user: string; schedule: string; timer: boolean; manage: boolean }[];
}
type Command = { action: 'TERM' | 'start' | 'stop'; target: string; identity?: string; label: string };

export function SystemTools() {
  const { systemId, systemName } = useActiveSystem();
  const { admin } = useAccess();
  const { t } = useI18n();
  const [kind, select] = useState<Kind>('processes');
  if (!admin) return <p role="alert" className="text-[var(--status-down)]">{t('access.restricted')}</p>;
  return <section className="space-y-4 min-w-0">
    <header>
      <p className="text-sm text-[var(--text-secondary)] break-all">{systemName} · {systemId}</p>
      <h1 className="text-2xl font-semibold">{t('systemTools.title')}</h1>
    </header>
    <div className="flex flex-wrap gap-1">
      {(Object.keys(tabs) as Kind[]).map(key => {
        const Icon = tabs[key];
        return <button key={key} aria-pressed={kind === key} onClick={() => select(key)}
          className={`btn btn-sm ${kind === key ? 'btn-cloud' : 'btn-ghost'}`}>
          <Icon size={16} />{t(`systemTools.${key}`)}</button>;
      })}
    </div>
    <InventoryPanel key={JSON.stringify([systemId, kind])} id={systemId} kind={kind} />
  </section>;
}

function InventoryPanel({ id, kind }: { id: string; kind: Kind }) {
  const { t } = useI18n();
  const [revision, refresh] = useState(0);
  const [inventory, setInventory] = useState<Inventory>();
  const [failed, setFailed] = useState(false);
  const [search, setSearch] = useState('');
  const [pending, setPending] = useState<Command>();
  const [confirmation, setConfirmation] = useState('');
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<'sent' | 'unconfirmed'>();
  const url = `/v1/systems/${encodeURIComponent(id)}/tools/`;
  const phrase = pending && `${pending.action} ${pending.target}`;

  useEffect(() => {
    const controller = new AbortController();
    const signal = controller.signal;
    fetchJson<Inventory>(url + kind, { signal, cache: 'no-store', headers: { 'X-System-Id': id } })
      .then(data => {
        if (data.systemId !== id || !Array.isArray(data.processes) || !Array.isArray(data.disks) ||
            !Array.isArray(data.jobs)) throw new Error();
        if (!signal.aborted) setInventory(data);
      })
      .catch(() => { if (!signal.aborted) setFailed(true); });
    return () => controller.abort();
  }, [url, id, kind, revision]);

  function reload() {
    setInventory(undefined);
    setFailed(false);
    setPending(undefined);
    setConfirmation('');
    refresh(n => n + 1);
  }

  async function submit() {
    if (!pending || busy || confirmation !== phrase || id !== getActiveSystemId()) return;
    setBusy(true);
    const { action, target, identity } = pending;
    try {
      const response = await fetchJson<{ success: boolean }>(url + 'control', {
        method: 'POST', headers: { 'X-System-Id': id }, body: JSON.stringify({ action, target, identity, confirmation }),
      });
      setResult(response.success ? 'sent' : 'unconfirmed');
    } catch { setResult('unconfirmed'); }
    finally { setBusy(false); reload(); }
  }

  function actionButton(command: Command) {
    return <button disabled={!!pending} className="btn btn-sm" onClick={() => {
      setPending(command); setResult(undefined); setConfirmation('');
    }}>{command.action === 'TERM' ? 'TERM' : t(`systemTools.${command.action}`)}</button>;
  }

  const match = (...fields: (string | number)[]) => fields.join(' ').toLowerCase().includes(search.trim().toLowerCase());
  const rows = kind === 'processes' ? inventory?.processes.filter(p => match(p.pid, p.name, p.user)).map(p =>
    <tr key={p.pid}>
      <td><strong className="break-all">{p.name}</strong><div className="text-[var(--text-secondary)]">{p.user} · PID {p.pid}</div></td>
      <td className="whitespace-nowrap">{p.cpu}%</td><td className="whitespace-nowrap">{formatBytes(p.ram)}</td>
      <td>{p.identity && actionButton({ action: 'TERM', target: String(p.pid), identity: p.identity, label: p.name })}</td>
    </tr>) : kind === 'storage' ? inventory?.disks.filter(d => match(d.mount, d.device, d.type)).map((d, i) =>
    <tr key={i}>
      <td className="break-all"><strong>{d.mount}</strong><div className="text-[var(--text-secondary)]">{d.device} · {d.type}</div></td>
      <td>{formatBytes(d.used)} / {formatBytes(d.total)}
        <progress className="block mt-1" value={d.used} max={d.total} /></td>
      <td>{formatBytes(d.available)}</td>
    </tr>) : inventory?.jobs.filter(j => match(j.name, j.user, j.schedule)).map(j =>
    <tr key={j.name}>
      <td className="break-all"><strong>{j.name}</strong><div className="text-[var(--text-secondary)]">{j.timer ? 'systemd' : 'cron · ' + j.user}</div></td>
      <td className="font-mono">{j.schedule}</td>
      <td>{j.manage && actionButton({ action: j.schedule === 'active' ? 'stop' : 'start', target: j.name, label: 'systemd' })}</td>
    </tr>);
  const headings = kind === 'processes' ? [t('systemTools.process'), 'CPU', 'RAM', ''] :
    kind === 'storage' ? [t('systemTools.mount'), t('systemTools.used'), t('systemTools.free')] :
      [t('systemTools.job'), t('systemTools.schedule'), ''];

  return <div className="space-y-3">
    <div className="flex items-center gap-2">
      <label className="cv-filter"><Search size={16} />
        <input className="cv-field" aria-label={t('systemTools.search')} placeholder={t('systemTools.search')} value={search}
          onChange={e => setSearch(e.target.value)} /></label>
      <button className="btn btn-sm" onClick={reload} disabled={busy}>
        <RefreshCw size={15} />{t('systemTools.refresh')}</button>
    </div>
    <p className="text-xs text-[var(--text-secondary)]">{t(`systemTools.${kind}Hint`)}</p>
    {inventory?.partial && <p className="text-sm" role="status">{t('systemTools.partial')}</p>}
    {result && <p role="status">{t(`systemTools.${result}`)}</p>}
    {pending && <div role="alert" className="cv-control-panel p-3 space-y-2 break-all">
      <p>{id} · {pending.label} · {t('systemTools.type')} <code>{phrase}</code></p>
      <div className="flex flex-wrap gap-2"><input className="cv-field" aria-label={t('systemTools.type')}
        disabled={busy} value={confirmation} onChange={e => setConfirmation(e.target.value)} />
        <button className={pending.action === 'TERM' ? 'btn btn-sm btn-danger' : 'btn btn-sm btn-cloud'} disabled={busy || confirmation !== phrase}
          onClick={submit}>{t('systemTools.confirm')}</button>
        <button className="btn btn-sm btn-ghost" disabled={busy} onClick={() => setPending(undefined)}>{t('systemTools.cancel')}</button>
      </div>
    </div>}
    {failed ? <p role="alert" className="text-[var(--status-down)]">{t('systemTools.failed')}</p> : !rows ? <span role="status" className="inline-flex items-center gap-2 text-sm text-[var(--text-secondary)]"><span className="spinner" aria-hidden="true" />{t('common.loading')}</span> :
      !rows.length ? <p>{t('systemTools.empty')}</p> :
        <div className="cv-inventory overflow-auto max-h-[62vh] rounded-[var(--radius-md)] border border-[var(--border-hairline)]">
          <table className="table tabular-nums">
            <thead><tr>{headings.map(h => <th key={h}>{h}</th>)}</tr></thead><tbody>{rows}</tbody>
          </table>
        </div>}
  </div>;
}
