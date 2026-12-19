import { useState } from 'react';
import { useI18n } from '../../../i18n';
import { mcpOperationsTr } from '../../../i18n/mcpOperationsTr';
import type { Operation, Permission } from '../../../api/mcp';

// Match Turkish dotted and dotless I as well as searches from ASCII keyboards.
function searchKey(value: string) {
  return value.toLocaleLowerCase('tr').replaceAll('ı', 'i').normalize('NFD').replace(/\p{Mark}/gu, '');
}

interface Props {
  catalog: Operation[];
  systemId: string;
  systems: string[];
  permissions: Permission[];
  change: (permissions: Permission[]) => void;
}

export function PermissionList({ catalog, systemId, systems, permissions, change }: Props) {
  const { t, language } = useI18n();
  const [query, setQuery] = useState('');
  const [selected, setSelected] = useState(false);
  const rules = permissions.filter(rule => rule.systemId === systemId);
  const term = searchKey(query.trim());
  const label = (action: Operation) => language === 'tr' && Object.hasOwn(mcpOperationsTr, action.id)
    ? mcpOperationsTr[action.id] : undefined;
  const actions = catalog.filter(action =>
    (!action.localOnly || (systemId === '*' ? systems.includes('local-host') : systemId === 'local-host')) &&
    (!action.remoteOnly || (systemId === '*' ? systems.some(id => id !== 'local-host') : systemId !== 'local-host')) &&
    action.targeted === (systemId !== 'hub') &&
    (!selected || rules.some(rule => rule.operation === action.id)) &&
    (!term || searchKey([action.id, action.description, action.route, label(action)].join(' ')).includes(term)));
  function update(id: string, mode: string, resourceId = '') {
    const other = permissions.filter(rule => rule.operation !== id || rule.systemId !== systemId);
    change(mode === 'off' ? other : [...other, { operation: id, systemId, resourceId, approval: mode === 'ask' }]);
  }
  return <div className="space-y-2">
    <div className="flex flex-wrap gap-2 items-center">
      <input className="input min-w-0 flex-1" type="search" value={query} aria-label={t('mcp.search')}
        placeholder={t('mcp.search')} onChange={e => setQuery(e.target.value)} />
      <button type="button" className={selected ? 'btn btn-cloud' : 'btn'} aria-pressed={selected}
        onClick={() => setSelected(!selected)}>{t('mcp.selected', { count: rules.length })}</button>
    </div>
    <div className="max-h-[36dvh] overflow-y-auto divide-y divide-[var(--border-hairline)] border border-[var(--border-hairline)] rounded-lg">
      {!actions.length && <p className="p-3">{t('mcp.none')}</p>}
      {actions.map(action => {
        const rule = rules.find(item => item.operation === action.id);
        const title = label(action);
        const mode = !rule ? 'off' : rule.approval || action.mandatoryApproval ? 'ask' : 'allowed';
        return <div key={action.id} className="p-3 space-y-2 hover:bg-[var(--bg-subtle)]">
          <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
            <div className="min-w-0 flex-1 break-words">
              <strong className="break-words">{title ?? action.id}</strong>
              <span className="ml-2 text-[var(--text-secondary)]">{t(action.readOnly ? 'mcp.read' : 'mcp.write')}</span>
              {action.highRisk && <strong className="ml-2 text-[var(--status-down)]">{t('mcp.risk')}</strong>}
              <p className="text-[var(--text-secondary)] mt-1">{title ? <code className="break-all">{action.id}</code> : action.description}</p>
              {action.requiresAllSystems && <strong>{t('mcp.allSystems')}</strong>}
            </div>
            <select className="input sm:w-44" data-enabled={!!rule} aria-label={title ? title + " · " + action.id : action.id} value={mode}
              onChange={e => update(action.id, e.target.value, rule?.resourceId)}>
              <option value="off">{t('mcp.off')}</option>
              {!action.mandatoryApproval && <option value="allowed">{t('mcp.allowed')}</option>}
              {(action.mandatoryApproval || !action.readOnly || rule?.approval) && <option value="ask">{t('mcp.ask')}</option>}
            </select>
          </div>
          {rule && action.resourceScoped && <label className="block">{t('mcp.container')}
            <input className="input w-full mt-1 font-mono" value={rule.resourceId}
              pattern="[0-9a-f]{64}" onChange={e => update(action.id, mode, e.target.value.trim())} />
          </label>}
        </div>;
      })}
    </div>
  </div>;
}
