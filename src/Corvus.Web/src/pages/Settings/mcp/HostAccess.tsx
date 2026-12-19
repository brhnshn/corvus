import { useEffect, useState } from 'react';
import { checkLocalHost } from '../../../api/hostAccess';
import { useI18n } from '../../../i18n';

export function HostAccess() {
  const { t } = useI18n();
  const [state, setState] = useState<Awaited<ReturnType<typeof checkLocalHost>>>();
  useEffect(() => {
    const controller = new AbortController();
    checkLocalHost(controller.signal).then(result => {
      if (!controller.signal.aborted) setState(result);
    });
    return () => controller.abort();
  }, []);
  return <section className="text-xs space-y-2" aria-live="polite">
    <h4 className="font-semibold">{t('mcp.hostCheck')}</h4>
    {!state ? t('mcp.probing') : <>
      <dl className="grid gap-3 sm:grid-cols-3">
        {(['shell', 'systemd', 'files'] as const).map(key => <div key={key}>
          <dt>{t(`mcp.${key}` as const)}</dt>
          <dd className="text-[var(--text-secondary)]">{t(!state[key] ? 'mcp.unavailable' :
            key === 'shell' ? 'mcp.hasProfile' : 'mcp.available')}</dd>
        </div>)}
      </dl>
      {Object.values(state).includes(false) && <p>{t('mcp.hostHint')} <code>docs/host-access.md</code></p>}
    </>}
  </section>;
}
