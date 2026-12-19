import { useState } from 'react';
import type { DockerContainer } from '../../types/docker';
import { getActiveSystemId } from '../../hooks/activeSystemStore';
import { useI18n } from '../../i18n';

export type AssetOperation = 'pull' | 'create' | 'delete' | 'connect' | 'disconnect';
export type Selection = { operation: AssetOperation; item?: { id: string; name: string } };
export type ContainerChoices = Pick<DockerContainer, 'Id' | 'Names'>[];

const errors = { 400: 'invalid', 401: 'denied', 403: 'denied', 404: 'missing', 409: 'conflict',
  429: 'busy', 501: 'upgrade', 503: 'offline' } as const;
const input = 'mt-1 w-full min-w-0 rounded border border-[var(--border-hairline)] bg-[var(--bg-canvas)] p-2 font-mono text-base sm:text-sm';

export function DockerAssetForm({ selection: { operation, item }, systemId, kind, containers, close, done }: {
  selection: Selection; systemId: string; kind: string; containers: ContainerChoices; close: () => void; done: () => void;
}) {
  const { t } = useI18n();
  const [name, setName] = useState('');
  const [accept, setAccept] = useState(false);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState<string>();
  const removing = operation === 'delete';
  const volume = removing && kind === 'volumes';
  const networking = operation === 'connect' || operation === 'disconnect';
  const choices = containers.filter(c => /^[a-f0-9]{64}$/.test(c.Id));
  const valid = removing ? name === item?.id && (!volume || accept)
    : networking ? choices.some(c => c.Id === name)
    : operation === 'pull' ? /^(?:[a-z0-9]+(?:[_-][a-z0-9]+)*\/)?[a-z0-9]+(?:[._-][a-z0-9]+)*:[a-zA-Z0-9_][a-zA-Z0-9_.-]{0,127}$/.test(name)
    : /^[A-Za-z0-9][A-Za-z0-9._-]{1,127}$/.test(name);
  const submit = async () => {
    if (pending || !valid || systemId !== getActiveSystemId()) return;
    setPending(true);
    setError(undefined);
    try {
      const response = await fetch(`/api/v1/systems/${encodeURIComponent(systemId)}/docker/inventory/${kind}`, {
        method: 'POST', credentials: 'include', redirect: 'error', signal: AbortSignal.timeout(200000),
        headers: { 'Content-Type': 'application/json', 'X-System-Id': systemId },
        body: JSON.stringify({ kind, operation, target: item?.id ?? name, confirmation: removing ? name : undefined,
          acceptDataLoss: accept, container: networking ? name : undefined })
      });
      if (systemId !== getActiveSystemId()) return;
      if (response.status === 204) return done();
      if (response.status === 401) window.dispatchEvent(new CustomEvent('corvus_unauthorized'));
      setError(t(`dockerInventory.${errors[response.status as keyof typeof errors] ?? 'unknown'}`));
    } catch {
      setError(t('dockerInventory.unknown'));
    } finally {
      setPending(false);
    }
  };
  return <form className="grid min-w-0 gap-3 rounded border border-[var(--border-hairline)] p-3"
    onSubmit={e => { e.preventDefault(); void submit(); }}>
    <strong className="break-all">{t(`dockerInventory.${operation}`)} · {systemId} · {item?.name ?? t(`dockerInventory.${kind as 'images' | 'volumes' | 'networks'}`)}</strong>
    {item && <code className="break-all select-all">{item.id}</code>}
    {(removing || networking) && <p className={volume ? 'text-[var(--status-down)] font-semibold' : 'text-[var(--status-warn)]'}>
      {t(volume ? 'dockerInventory.loss' : removing ? 'dockerInventory.permanent' : 'dockerInventory.networkRisk')}</p>}
    {networking ? <label className="min-w-0">{t('dockerInventory.container')}
      <select required disabled={pending} value={name} className={input} onChange={e => setName(e.target.value)}>
        <option value="">—</option>
        {choices.map(c => <option key={c.Id} value={c.Id}>{c.Names?.[0]} · {c.Id.slice(0, 12)}</option>)}
      </select>{name && <code className="break-all">{name}</code>}</label>
      : <label className="min-w-0">{t(removing ? 'dockerInventory.confirm' : operation === 'pull' ? 'dockerInventory.image' : 'dockerInventory.name')}
        <input className={input} disabled={pending} required autoComplete="off" autoCapitalize="none" spellCheck={false}
          maxLength={operation === 'pull' ? 255 : 128} value={name} onChange={e => setName(e.target.value)} /></label>}
    {volume && <label className="flex gap-2 items-center">
      <input type="checkbox" required disabled={pending} checked={accept} onChange={e => setAccept(e.target.checked)} />
      {t('dockerInventory.accept')}</label>}
    {error && <p role="alert" className="text-[var(--status-down)]">{error}</p>}
    <div className="flex flex-wrap gap-2">
      <button type="submit" disabled={pending || !valid} className={removing ? 'btn btn-danger' : 'btn btn-cloud'}>
        {pending ? t('common.loading') : t(`dockerInventory.${operation}`)}</button>
      <button type="button" className="btn" disabled={pending} onClick={close}>{t('common.cancel')}</button>
    </div>
  </form>;
}
