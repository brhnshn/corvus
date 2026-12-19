import { useEffect, useState } from 'react';
import { mcp } from '../../api/mcp';
import { Box, Folder, Terminal, Server, Database, CheckCircle2, CircleDashed } from 'lucide-react';
import { accessKeys, type Checks, type Policy } from '../../api/setup';
import { useI18n } from '../../i18n';

function ConnectionCount() {
  const { t } = useI18n();
  const [count, setCount] = useState<number | null>();
  useEffect(() => {
    const controller = new AbortController();
    mcp.connections(controller.signal).then(items => {
      if (!controller.signal.aborted) setCount(items.filter(c => !c.revoked && Date.parse(c.expiresAt) > Date.now()).length);
    }).catch(() => { if (!controller.signal.aborted) setCount(null); });
    return () => controller.abort();
  }, []);
  return <div className="setup-total">{t('setup.connections')}<b>{count === null ? t('setup.unknown') : count ?? '…'}</b></div>;
}

const icons = { database:Database, docker:Box, files:Folder, terminal:Terminal, systemd:Server };

interface Props {
  checks: Checks;
  policy: Policy;
  step: number;
  change: (policy: Policy) => void;
}

export function Capabilities({ checks, policy, step, change }: Props) {
  const { t, language } = useI18n();
  return <>
    <p className="text-xs font-mono">{checks.systemId} · {checks.version} · {new Date(checks.serverTime).toLocaleString(language)}</p>
    <div className="setup-list">
      {(['database', ...accessKeys] as const).map(key => {
        const ready = checks[key];
        const enabled = key === 'database' || policy[key];
        const editable = key !== 'database' && step === 3;
        if (step === 3 && key === 'database' && ready) return null;
        const Icon = editable ? icons[key] : ready ? CheckCircle2 : CircleDashed;
        return <div className="setup-item" key={key}>
          <Icon size={18} aria-hidden="true" style={{ color: editable ? 'currentColor' : ready ? 'var(--status-up)' : 'var(--status-warn)' }} />
          <div>
            <strong>{t(`setup.${key}` as const)}</strong>
            {(!ready || editable) && <p>{ready ? t(`setup.${key}Hint` as const) : t(`setup.${key}Missing` as const)}</p>}
          </div>
          {editable ? <input type="checkbox" aria-label={t(`setup.${key}` as const)} checked={enabled}
            disabled={!ready && !enabled} onChange={e => change({ ...policy, [key]: e.target.checked })} />
            : <span>{step === 5 && key !== 'database'
              ? <>{enabled ? t('setup.on') : t('setup.off')}{!ready && <small> · {t('setup.unavailable')}</small>}</>
              : t(ready ? 'setup.ready' : 'setup.unavailable')}</span>}
        </div>;
      })}
    </div>
    {step === 5 && <ConnectionCount />}
    {(!checks.systemd || !checks.files || !checks.terminal) && <details>
      <summary className="cursor-pointer">{t('setup.help')}</summary>
      <p className="my-3">{t('setup.host')}</p>
      <code>sudo bash deploy/host-access/setup.sh enable --apply</code>
    </details>}
    {step !== 2 && <p>{t('setup.socket')}</p>}
  </>;
}
