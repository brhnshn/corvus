import { useAccess, type Feature } from '../hooks/useCapabilities';
import { useActiveSystem } from '../hooks/useActiveSystem';
import { useI18n } from '../i18n';

const labels = { docker: 'Docker', compose: 'Compose', systemd: 'systemd', journal: 'Journal' };

export function TargetAccess({ features = ['docker', 'compose', 'systemd', 'journal'] }: { features?: Feature[] }) {
  const { t } = useI18n();
  const { systemName } = useActiveSystem();
  const { status, admin, allows } = useAccess();
  const describe = (feature: Feature) => {
    if (feature === 'docker' || feature === 'systemd') {
      if (!allows(`${feature}.read`)) return feature;
      return allows(`${feature}.manage`) ? 'ready' : 'readonly';
    }
    if (!admin) return 'restricted';
    if (feature === 'journal') return allows('journal.read') ? 'ready' : 'journal';
    if (allows('compose.manage')) return 'ready';
    return allows('compose.files') ? 'files' : 'compose';
  };
  return (
    <section role="status" className="space-y-2 rounded-lg border border-[var(--border-hairline)] bg-[var(--bg-card)] p-4 text-xs">
      <h3 className="font-medium break-words">{t('access.title', { name: systemName })}</h3>
      {status !== 'online' ? <p className="text-[var(--status-warn)]">{t(`access.${status}`)}</p> :
        <dl className="grid gap-3 sm:grid-cols-2 lg:grid-flow-col lg:auto-cols-fr lg:grid-cols-none">
          {features.map(feature => {
            const description = describe(feature);
            return <div key={feature}>
              <dt className="font-mono text-[var(--text-muted)]">{labels[feature]}</dt>
              <dd className={description === 'ready' ? 'text-[var(--status-up)]' : 'text-[var(--text-secondary)]'}>
                {t(`access.${description}`)}
              </dd>
            </div>;
          })}
        </dl>}
    </section>
  );
}
