import './mcp.css';
import { HostAccess } from './HostAccess';
import { useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Button } from '../../../components/ui/Button';
import { useI18n } from '../../../i18n';
import type { Connection, Grant, McpData } from '../../../api/mcp';
import { initialGrant, localDate } from '../../../utils/mcp';
import { PermissionList } from './PermissionList';

interface Props {
  wizard?: boolean;
  preset?: 'ram' | 'wide' | 'advanced';
  data: McpData;
  current?: Connection;
  busy: boolean;
  close: () => void;
  save: (grant: Grant) => void;
}

export function GrantForm({ current, data, busy, close, save, preset, wizard }: Props) {
  const { t } = useI18n();
  const [approved, approve] = useState(false);
  const [grant, setGrant] = useState(() => {
    const initial = initialGrant(current);
    if (!current && (preset === 'ram' || preset === 'wide')) {
      initial.systemIds = ['local-host'];
      initial.fullAccess = preset === 'wide';
      if (preset === 'ram') initial.permissions = [{ operation:'memory_read', systemId:'local-host', resourceId:'', approval:false }];
    }
    return initial;
  });
  const [shared, setShared] = useState(() => grant.permissions.some(rule => rule.systemId === '*'));
  const [focus, setFocus] = useState('');
  const { systemIds, hub, fullAccess, permissions, includeFutureSystems } = grant;
  const targets = [...(hub ? ['hub'] : []), ...(shared && (systemIds.length || includeFutureSystems) ? ['*'] : systemIds)];
  const target = targets.includes(focus) ? focus : targets[0];
  const systems = data.systems.map(({ id, name }) => ({ id, name }));
  if (!systems.some(s => s.id === 'local-host')) systems.unshift({ id: 'local-host', name: 'Corvus' });
  for (const id of systemIds) if (!systems.some(s => s.id === id)) systems.push({ id, name: id });
  const risk = fullAccess || data.catalog.some(op => op.highRisk && permissions.some(rule => rule.operation === op.id));
  const valid = (!wizard || !fullAccess || approved) && (systemIds.length || hub || includeFutureSystems) && (fullAccess || permissions.length) &&
    permissions.every(rule => !rule.resourceId || /^[a-f0-9]{64}$/.test(rule.resourceId));
  function patch(values: Partial<Grant>) {
    const next = { ...grant, ...values };
    next.permissions = next.permissions.filter(rule => {
      if (rule.systemId === 'hub') return next.hub;
      if (rule.systemId === '*') {
        const op = data.catalog.find(item => item.id === rule.operation);
        if (op?.localOnly) return next.systemIds.includes('local-host');
        if (op?.remoteOnly) return next.systemIds.some(id => id !== 'local-host');
        return next.systemIds.length > 0;
      }
      return next.systemIds.includes(rule.systemId);
    });
    approve(false);
    setGrant(next);
  }
  function toggle(label: string, checked: boolean, onChange: (value: boolean) => void) {
    return <label key={label} className="flex items-center gap-2 py-1 cursor-pointer [overflow-wrap:anywhere]">
      <input type="checkbox" className="size-4 shrink-0 accent-[var(--action)]" checked={checked}
        onChange={e => onChange(e.target.checked)} />{label}
    </label>;
  }
  return <form className="card p-4 sm:p-6 text-xs mcp-form" onSubmit={event => {
    event.preventDefault();
    if (valid && !busy) save({
      ...grant, name: grant.name.trim(), permissions: fullAccess ? [] : permissions,
      includeFutureSystems: fullAccess && includeFutureSystems,
      includeFutureOperations: fullAccess && grant.includeFutureOperations,
    });
  }}>
    <fieldset disabled={busy} className="space-y-4 min-w-0">
      <legend className="font-semibold text-sm mb-3">{t(current ? 'mcp.edit' : 'mcp.create')}</legend>
      <div className="grid sm:grid-cols-2 gap-3">
        <label>{t('mcp.name')}
          <input required maxLength={80} className="input mt-1 w-full" value={grant.name} onChange={e => patch({ name: e.target.value })} />
        </label>
        <label className="min-w-0">{t('mcp.expires')}
          <input required className="input mt-1 w-full min-w-0" type="datetime-local" value={localDate(grant.expiresAt)}
            min={localDate(new Date(data.loadedAt).toISOString())} max={localDate(new Date(data.loadedAt + 366 * 86400000).toISOString())}
            onChange={e => patch({ expiresAt: e.target.value && new Date(e.target.value).toISOString() })} />
        </label>
      </div>
      <section>
        <h3 className="font-semibold mb-1">{t('mcp.targets')}</h3>
        <div className="flex flex-wrap gap-x-5 gap-y-1">
          {toggle(t('mcp.hub'), hub, value => patch({ hub: value }))}
          {systems.map(({ id, name }) => toggle(name + ' · ' + id, systemIds.includes(id), checked => {
            patch({ systemIds: checked ? [...systemIds, id] : systemIds.filter(item => item !== id) });
            if (checked) setFocus(id);
          }))}
        </div>
      </section>
      {systemIds.includes('local-host') && <HostAccess />}
      <section className="bg-[var(--bg-subtle)] p-3 rounded-lg">
        <div className="font-semibold">{toggle(t('mcp.full'), fullAccess, value => patch({ fullAccess: value, includeFutureSystems: false, includeFutureOperations: false }))}</div>
        {fullAccess && toggle(t('mcp.futureOperations'), grant.includeFutureOperations, value => patch({ includeFutureOperations: value }))}
        {!fullAccess && <>
          {toggle(t('mcp.scope'), shared, value => {
            setShared(value);
            patch({ permissions: permissions.filter(rule => rule.systemId === 'hub'), includeFutureSystems: false });
          })}
          <p className="text-[var(--text-secondary)]">{t('mcp.reset')}</p>
        </>}
        {fullAccess && toggle(t('mcp.futureSystems'), includeFutureSystems, value => patch({ includeFutureSystems: value }))}
        {fullAccess && <p>{t('mcp.mandatory')} {hub && t('mcp.allSystems')}</p>}
        {risk && <p role="alert" className="mt-2 border-l-2 border-[var(--status-down)] pl-2">{t('mcp.warning')}</p>}
      </section>
      {!fullAccess && target && <>
        <label className="block">{t('mcp.permissions')}
          <select className="input mt-1 w-full" value={target} onChange={e => setFocus(e.target.value)}>
            {targets.map(id => <option key={id} value={id}>{id === 'hub' ? t('mcp.hub') : id === '*' ? t('mcp.scope') :
              systems.find(item => item.id === id)?.name + ' · ' + id}</option>)}
          </select>
        </label>
        <PermissionList systems={systemIds} catalog={data.catalog} systemId={target} permissions={permissions} change={value => patch({ permissions: value })} />
      </>}
      <div className="flex flex-wrap items-center gap-2">
        {wizard && fullAccess && <label className="flex gap-2 items-center w-full">
          <input type="checkbox" checked={approved} required onChange={e => approve(e.target.checked)} />
          {t('setup.agree')}
        </label>}
        <p className="mr-auto">{!valid ? t('mcp.required') : fullAccess ? t('mcp.full') : t('mcp.selected', { count: permissions.length })}</p>
        {current && <p>{t('mcp.rotate')}</p>}
        <Button type="button" onClick={close}>{t('common.cancel')}</Button>
        <Button variant="primary" type="submit" disabled={!valid || !grant.name.trim() || busy} icon={<ShieldCheck size={15} />}>
          {t(current ? 'common.save' : 'mcp.issue')}
        </Button>
      </div>
    </fieldset>
  </form>;
}
