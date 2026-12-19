import '../../components/ui/managedControls.css';
import { useEffect, useState } from 'react';
import { CalendarClock, History, Plus, RefreshCw } from 'lucide-react';
import { useI18n } from '../../i18n';
import { fetchJson } from '../../api/http';
import { useAccess } from '../../hooks/useCapabilities';
import { useActiveSystem } from '../../hooks/useActiveSystem';
import { getActiveSystemId } from '../../hooks/activeSystemStore';

type Operation = 'enable' | 'disable' | 'run' | 'delete';
type Outcome = 'running' | 'success' | 'unconfirmed' | 'offline' | 'revoked' | 'interrupted' | 'missing' | 'missed';
interface Task {
  id: string; enabled: boolean; owner: string; running: boolean; due: number; revision: number;
  spec: { containerId: string; action: 'start' | 'restart'; intervalMinutes: number; dailyMinute: number };
}
interface Page {
  systemId: string; online: boolean; tasks: Task[];
  targets: { id: string; name: string }[];
  runs: { id: string; taskId: string; actor: string; started: number; outcome: Outcome; manual: boolean }[];
}

export function AutomationsPage() {
  const { admin } = useAccess();
  const { t } = useI18n();
  const { systemId, systemName } = useActiveSystem();
  return admin ? <Center key={systemId} id={systemId} name={systemName} /> : <p role="alert" className="text-[var(--status-down)]">{t('access.restricted')}</p>;
}

function Center({ id, name }: { id: string; name: string }) {
  const { t, language } = useI18n();
  const [page, setPage] = useState<Page>();
  const [error, setError] = useState(false);
  const [version, refresh] = useState(0);
  const [notice, setNotice] = useState<Outcome | 'saved' | 'failed'>();
  const [daily, setDaily] = useState(false);
  const [busy, setBusy] = useState(false);
  const [pending, setPending] = useState<{ task: Task; operation: Operation }>();
  const url = '/v1/systems/' + encodeURIComponent(id) + '/automations';
  function reload() {
    setPending(undefined);
    setPage(undefined);
    setError(false);
    refresh(v => v + 1);
  }
  useEffect(() => {
    const controller = new AbortController();
    fetchJson<Page>(url, { cache: 'no-store', signal: controller.signal, headers: { 'X-System-Id': id } })
      .then(data => {
        if (data.systemId !== id || !Array.isArray(data.tasks) || !Array.isArray(data.targets) || !Array.isArray(data.runs))
          throw new Error();
        if (!controller.signal.aborted) setPage(data);
      })
      .catch(() => { if (!controller.signal.aborted) setError(true); });
    return () => controller.abort();
  }, [id, url, version]);

  async function write(path: string, payload: object) {
    if (busy || id !== getActiveSystemId()) return;
    setBusy(true);
    setNotice(undefined);
    try {
      const result = await fetchJson<{ outcome?: Outcome }>(url + path, {
        method: 'POST', body: JSON.stringify(payload), headers: { 'X-System-Id': id },
      });
      setNotice(result.outcome ?? 'saved');
    } catch { setNotice('failed'); }
    finally { setBusy(false); reload(); }
  }

  function create(form: HTMLFormElement) {
    const data = new FormData(form);
    const [hours, minutes] = String(data.get('time')).split(':').map(Number);
    void write('', { containerId: data.get('container'), action: data.get('action'),
      intervalMinutes: daily ? 0 : Number(data.get('interval')), dailyMinute: daily ? hours * 60 + minutes : -1 });
  }

  function date(seconds: number) {
    return new Date(seconds * 1000).toLocaleString(language, { dateStyle: 'short', timeStyle: 'medium', timeZone: 'UTC' });
  }

  function schedule(task: Task) {
    const { intervalMinutes, dailyMinute } = task.spec;
    return intervalMinutes ? t('automationCenter.every', { minutes: intervalMinutes }) :
      t('automationCenter.daily') + ' ' + new Date(dailyMinute * 60000).toISOString().slice(11, 16);
  }

  function renderTask(task: Task) {
    const container = page?.targets.find(c => c.id === task.spec.containerId);
    const actions: Operation[] = [task.enabled ? 'disable' : 'enable', 'run', 'delete'];
    const history = page?.runs.filter(run => run.taskId === task.id) ?? [];
    return <article key={task.id} className="border border-[var(--border-hairline)] rounded-[var(--radius-md)] p-4 space-y-3">
      <header className="flex flex-wrap gap-2 items-center">
        <h2 className="font-semibold break-all">{container?.name ?? t('automationCenter.missing')} · {t(`automationCenter.${task.spec.action}`)}</h2>
        <span className="rounded-full border border-[var(--border-strong)] px-2 py-0.5 text-xs">{t(task.running ? 'automationCenter.running' :
          task.enabled ? 'automationCenter.enabled' : 'automationCenter.disabled')}</span>
      </header>
      <code className="block text-xs break-all text-[var(--text-secondary)]">{task.spec.containerId}</code>
      <p className="text-sm break-words">{schedule(task)} · {task.owner}
        {task.enabled && <> · {t('automationCenter.next')} {date(task.due)} UTC</>}</p>
      <div className="flex flex-wrap gap-2">
        {actions.map(operation => <button key={operation} className={operation === 'delete' ? 'btn btn-sm btn-danger' : 'btn btn-sm'}
          disabled={busy || task.running || !!pending || (!container && (operation === 'run' || operation === 'enable'))}
          onClick={() => { setPending({ task, operation }); setNotice(undefined); }}>
          {t(`automationCenter.${operation}`)}</button>)}
      </div>
      {pending?.task.id === task.id && <div className="cv-control-panel p-3 space-y-2" role="alert">
        <p className="break-all">{id} · {container?.name ?? task.spec.containerId} · {t(`automationCenter.${task.spec.action}`)}
          {' · '}{t(`automationCenter.${pending.operation}`)} · {schedule(task)}</p>
        <p className="text-sm">{t(`automationCenter.${pending.operation}Hint`)}</p>
        <button disabled={busy} className={pending.operation === 'delete' ? 'btn btn-sm btn-danger' : 'btn btn-sm btn-cloud'}
          onClick={() => write('/' + task.id + '/' + pending.operation,
            { revision: task.revision, confirmation: pending.operation + ' ' + task.id })}>
          {t('automationCenter.confirm')}</button>
        <button disabled={busy} className="btn btn-sm btn-ghost" onClick={() => setPending(undefined)}>{t('automationCenter.cancel')}</button>
      </div>}
      <details className="text-sm">
        <summary className="cursor-pointer"><History size={15} className="inline" /> {t('automationCenter.history')} ({history.length})
          {history.length > 0 && ' · ' + t(`automationCenter.${history[0].outcome}`)}</summary>
        {history.map(run => <p className="border-t border-[var(--border-hairline)] py-2 break-words" key={run.id}>
          {date(run.started)} UTC · {run.actor} · {t(run.manual ? 'automationCenter.manual' : 'automationCenter.scheduled')} · {t(`automationCenter.${run.outcome}`)}
        </p>)}
      </details>
    </article>;
  }

  const available = page?.targets.filter(c => !page.tasks.some(task => task.spec.containerId === c.id));
  return <section className="space-y-4 min-w-0">
    <header className="flex flex-wrap items-center justify-between gap-2">
      <div><p className="text-sm text-[var(--text-secondary)] break-all">{name} · {id}</p>
        <h1 className="text-2xl font-semibold"><CalendarClock className="inline" /> {t('automationCenter.title')}</h1></div>
      <button className="btn btn-sm" onClick={reload} disabled={busy}><RefreshCw size={15} />{t('automationCenter.refresh')}</button>
    </header>
    {notice && <p role="status">{t(`automationCenter.${notice}`)}</p>}
    {error ? <p role="alert" className="text-[var(--status-down)]">{t('automationCenter.failed')}</p> : !page ? <span role="status" className="inline-flex items-center gap-2 text-sm text-[var(--text-secondary)]"><span className="spinner" aria-hidden="true" />{t('common.loading')}</span> :
      <>
        {!page.online ? <p role="alert" className="text-[var(--status-down)]">{t('automationCenter.offline')}</p> : !available?.length ?
          <p>{t('automationCenter.noTargets')}</p> :
          <form className="cv-control-panel p-4 space-y-3" onSubmit={e => { e.preventDefault(); create(e.currentTarget); }}>
            <div className="grid gap-3 grid-cols-1 md:grid-cols-2 xl:grid-cols-4">
              <label className="cv-field-label">{t('automationCenter.container')}
                <select name="container" className="cv-field w-full" defaultValue="" required>
                  <option value="" disabled>—</option>
                  {available.map(c => <option key={c.id} value={c.id}>{c.name} · {c.id.slice(0, 12)}</option>)}
                </select></label>
              <label className="cv-field-label">{t('automationCenter.action')}
                <select className="cv-field w-full" name="action">
                  <option value="start">{t('automationCenter.start')}</option><option value="restart">{t('automationCenter.restart')}</option>
                </select></label>
              <label className="cv-field-label">{t('automationCenter.frequency')}
                <select className="cv-field w-full" value={daily ? 'daily' : 'interval'} onChange={e => setDaily(e.target.value === 'daily')}>
                  <option value="interval">{t('automationCenter.interval')}</option><option value="daily">{t('automationCenter.daily')}</option>
                </select></label>
              {daily ? <label key="utc" className="cv-field-label">UTC<input className="cv-field w-full" name="time" type="time" required defaultValue="03:00" /></label> :
                <label key="interval" className="cv-field-label">{t('automationCenter.minutes')}
                  <input className="cv-field w-full" type="number" name="interval" min={5} max={10080} required defaultValue={60} /></label>}
            </div>
            <p className="text-xs text-[var(--text-secondary)]">{t('automationCenter.hint')}</p>
            <button disabled={busy || !!pending} className="btn btn-sm btn-cloud"><Plus size={16} />{t('automationCenter.add')}</button>
          </form>}
        {!page.tasks.length && <p>{t('automationCenter.empty')}</p>}
        {page.tasks.map(renderTask)}
      </>}
  </section>;
}
