import { DockerAssetForm, type Selection, type ContainerChoices } from './DockerAssetForm';
import { useEffect, useState } from 'react';
import { fetchJson } from '../../api/http';
import { SegmentedTabs } from '../../components/ui/SegmentedTabs';
import { getActiveSystemId } from '../../hooks/activeSystemStore';
import { useAccess } from '../../hooks/useCapabilities';
import { useI18n } from '../../i18n';
import { formatBytes } from '../../utils/format';

const kinds = ['images', 'volumes', 'networks'] as const;
type Kind = typeof kinds[number];
type Item = { id: string; name: string; driver?: string; sizeBytes?: number };
const pageSize = 100;

// Only project the fields intended for display. Never render Docker metadata or raw errors.
function parseInventory(raw: unknown, systemId: string, kind: Kind): Item[] {
  const data = raw as { systemId: string; kind: Kind; items: Item[] };
  if (data?.systemId !== systemId || data.kind !== kind || !Array.isArray(data.items))
    throw new Error('Invalid inventory');
  return data.items.map(({ id, name, driver, sizeBytes }) => {
    if (typeof id !== 'string' || !id || typeof name !== 'string' ||
        (driver != null && typeof driver !== 'string') ||
        (sizeBytes != null && (!Number.isSafeInteger(sizeBytes) || sizeBytes < 0)))
      throw new Error('Invalid item');
    return { id, name, driver, sizeBytes };
  });
}

function InventoryRows({ systemId, kind, containers }: { systemId: string; kind: Kind; containers: ContainerChoices }) {
  const manage = useAccess().allows('docker.assets');
  const [selection, select] = useState<Selection>();
  const [reload, setReload] = useState(0);
  const start = kind === 'images' ? 'pull' : 'create';
  const { t } = useI18n();
  const [items, setItems] = useState<Item[] | null>();
  const [limit, setLimit] = useState(pageSize);
  useEffect(() => {
    if (getActiveSystemId() !== systemId) return;
    let disposed = false;
    const controller = new AbortController();
    const timeout = window.setTimeout(() => controller.abort(), 25000);
    fetchJson<unknown>(`/v1/systems/${encodeURIComponent(systemId)}/docker/inventory/${kind}`, {
      headers: { 'X-System-Id': systemId }, signal: controller.signal, cache: 'no-store'
    }).then(data => {
      if (!disposed && systemId === getActiveSystemId()) setItems(parseInventory(data, systemId, kind));
    }).catch(() => {
      if (!disposed && systemId === getActiveSystemId()) setItems(null);
    }).finally(() => window.clearTimeout(timeout));
    return () => {
      disposed = true;
      controller.abort();
      window.clearTimeout(timeout);
    };
  }, [systemId, kind, reload]);

  if (!items) return (
    <p role="status">{t(items === undefined ? 'common.loading' : items === null ? 'dockerInventory.error' : 'dockerInventory.empty')}</p>
  );
  return (
    <>
      {reload > 0 && <p role="status">{t('dockerInventory.success')}</p>}
      {manage && (selection ? <DockerAssetForm systemId={systemId} kind={kind} containers={containers}
        selection={selection} close={() => select(undefined)} done={() => {
          select(undefined);
          setItems(undefined);
          setReload(n => n + 1);
        }} /> : <button className="btn btn-cloud" type="button" onClick={() => select({ operation: start })}>{t(`dockerInventory.${start}`)}</button>)}
      {!items.length && <p role="status">{t('dockerInventory.empty')}</p>}
      <ul className="max-h-64 overflow-auto divide-y divide-[var(--border-hairline)]">
        {items.slice(0, limit).map((item, index) => (
          <li key={index + '/' + item.id} className="grid gap-1 py-2 sm:grid-cols-[2fr_1fr_1fr]">
            <span className="font-mono break-all">{item.name || item.id}</span>
            <span className="text-[var(--text-muted)] break-all">{item.name && item.id !== item.name ? item.id.replace(/^sha256:/, '').slice(0, 12) : ''}</span>
            <span className="break-all">{kind === 'images' ? (item.sizeBytes != null ? formatBytes(item.sizeBytes) : '—') : item.driver || '—'}</span>
            {manage && !selection && (kind === 'images' || (kind === 'volumes' && item.driver === 'local') ||
              (kind === 'networks' && item.driver === 'bridge' && !['bridge', 'host', 'none', 'ingress', 'docker_gwbridge'].includes(item.name))) &&
              <div className="flex flex-wrap gap-2 sm:col-span-3">
                {kind === 'networks' && (['connect', 'disconnect'] as const).map(operation =>
                  <button type="button" key={operation} className="btn" onClick={() => select({ item, operation })}>{t(`dockerInventory.${operation}`)}</button>)}
                <button type="button" className="btn btn-danger" onClick={() => select({ item, operation: 'delete' })}>
                  {t('dockerInventory.delete')}</button>
              </div>}
          </li>
        ))}
      </ul>
      {items.length > limit && (
        <button type="button" className="btn btn-cloud" onClick={() => setLimit(n => n + pageSize)}>
          {t('containers.showMoreRows', { count: items.length - limit })}
        </button>
      )}
    </>
  );
}

export function DockerInventory({ systemId, containers = [] }: { systemId: string; containers?: ContainerChoices }) {
  const { t } = useI18n();
  const { admin, allows } = useAccess();
  const [open, setOpen] = useState(false);
  const [kind, setKind] = useState<Kind>('images');
  const [revision, setRevision] = useState(0);
  if (!admin || !allows('docker.read')) return null;
  return (
    <details className="rounded-lg border border-[var(--border-hairline)] bg-[var(--bg-card)] p-4 text-xs space-y-2"
      onToggle={event => setOpen(event.currentTarget.open)}>
      <summary className="font-medium cursor-pointer">{t('dockerInventory.title', { target: systemId })}</summary>
      {open && <>
        <div className="flex flex-wrap gap-2 items-center justify-between">
          <SegmentedTabs size="sm" activeTab={kind}
            tabs={kinds.map(id => ({ id, label: t(`dockerInventory.${id}`) }))}
            onChange={value => setKind(value as Kind)} />
          <button className="btn btn-cloud" type="button" onClick={() => setRevision(n => n + 1)}>{t('common.refresh')}</button>
        </div>
        <InventoryRows containers={containers} key={systemId + '/' + kind + '/' + revision} systemId={systemId} kind={kind} />
      </>}
    </details>
  );
}
