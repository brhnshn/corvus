import { useI18n } from '../../i18n';
import type { Project } from './useComposeInventory';

export function ComposeInventory({ projects }: { projects?: Project[] | null }) {
  const { t } = useI18n();
  return (
    <section className="rounded-lg border border-[var(--border-hairline)] bg-[var(--bg-card)] p-4 text-xs space-y-2">
      <h3 className="font-medium">{t('inventory.title')}</h3>
      {!projects?.length ?
        <p role="status">{t(projects === undefined ? 'common.loading' : projects === null ? 'inventory.error' : 'inventory.empty')}</p> :
        <ul className="max-h-64 overflow-auto divide-y divide-[var(--border-hairline)]">
          {projects.map(p => (
            <li key={p.name} className="grid gap-1 py-2 sm:grid-cols-[1fr_1fr_2fr]">
              <span className="font-mono break-all">{p.name}</span>
              <span className="text-[var(--text-muted)]">{t('inventory.count', { count: p.containers })}</span>
              <span>{t(`inventory.${p.status}`)}</span>
            </li>
          ))}
        </ul>}
    </section>
  );
}
