import { useEffect, useState } from 'react';
import { Eraser, Keyboard, Plug, Unplug } from 'lucide-react';
import '@xterm/xterm/css/xterm.css';
import { useContainerTerminal } from '../Containers/useContainerTerminal';
import { useActiveSystem } from '../../hooks/useActiveSystem';
import { useAccess } from '../../hooks/useCapabilities';
import { useI18n } from '../../i18n';
import { fetchJson } from '../../api/http';

function TerminalSession({ close }: { close: () => void }) {
  const { t } = useI18n();
  const { connectionState, errorMessage, focusTerminal, handleClear, handleReconnect, terminalElementRef } =
    useContainerTerminal('', undefined, true);
  const online = connectionState === 'connected';
  const connecting = connectionState === 'connecting';
  return <>
    <div className="flex items-center flex-wrap gap-2 my-3">
      <span className="mr-auto text-xs" role="status">
        {errorMessage || (online ? t('containers.terminalConnected') :
          connecting ? t('hostTerminal.connecting') : t('hostTerminal.ended'))}
      </span>
      {online && <>
        <button className="btn min-h-11" onClick={focusTerminal} aria-label={t('hostTerminal.focus')}><Keyboard size={17}/></button>
        <button className="btn min-h-11" onClick={handleClear}><Eraser size={15}/>{t('hostTerminal.clear')}</button>
      </>}
      {!connecting && !online && <button className="btn min-h-11" onClick={handleReconnect}>{t('hostTerminal.retry')}</button>}
      <button className="btn min-h-11" onClick={close}><Unplug size={16}/>{t('hostTerminal.disconnect')}</button>
    </div>
    <div ref={terminalElementRef} className="rounded-xl bg-bg-canvas p-3 w-full min-w-0 overflow-hidden"
      style={{ height: 'clamp(240px,60dvh,900px)' }} />
  </>;
}

export function HostTerminalPage() {
  const { systemId } = useActiveSystem();
  const { admin } = useAccess();
  return <HostTerminalTarget key={JSON.stringify([systemId, admin])} />;
}

function HostTerminalTarget() {
  const { t } = useI18n();
  const { admin } = useAccess();
  const { systemId, systemName } = useActiveSystem();
  const [permission, setPermission] = useState<{ id: string; enabled: boolean; error?: boolean }>();
  const [open, setOpen] = useState<string>();
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    if (!admin) return;
    const ctl = new AbortController();
    fetchJson<{ enabled: boolean }>('/v1/systems/' + encodeURIComponent(systemId) + '/shell/status',
      { signal: ctl.signal, headers: { 'X-System-Id': systemId } })
      .then(data => { if (!ctl.signal.aborted) setPermission({ id: systemId, enabled: data.enabled === true }); })
      .catch(() => { if (!ctl.signal.aborted) setPermission({ id: systemId, enabled: false, error: true }); });
    return () => ctl.abort();
  }, [admin, systemId, attempt]);
  const current = admin && permission?.id === systemId ? permission : null;
  return <section className="max-w-5xl mx-auto">
    <h1 className="text-xl font-semibold">{t('hostTerminal.title')}</h1>
    <p className="my-2 font-mono text-sm break-all">{systemName} · {systemId}</p>
    {current?.enabled && open === systemId ? <TerminalSession key={systemId} close={() => setOpen(undefined)}/> :
      <div className="rounded-xl border border-[var(--border-hairline)] bg-[var(--bg-card)] p-5 mt-5 space-y-4">
        <p className="text-sm text-[var(--text-secondary)]" role="status">
          {!admin ? t('access.restricted') : !current ? t('common.loading') :
            current.error ? t('hostTerminal.error') : current.enabled ? t('hostTerminal.hint') : t('hostTerminal.disabled')}
        </p>
        {current?.enabled ? <button className="btn btn-cloud min-h-11" onClick={() => setOpen(systemId)}>
          <Plug size={16}/>{t('hostTerminal.connect')}</button> :
          admin && current && <button className="btn min-h-11" onClick={() => setAttempt(v => v + 1)}>{t('common.refresh')}</button>}
      </div>}
  </section>;
}
