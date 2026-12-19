import { createContext, useContext } from 'react';

export type ToolScope = 'viewer' | 'local-admin' | 'remote-admin';
export const ToolScopeContext = createContext<ToolScope>('viewer');

export function pageVisible(id: string, scope: ToolScope) {
  if (id === 'backups') return scope === 'local-admin';
  if (['files', 'terminal', 'system', 'automation'].includes(id)) return scope !== 'viewer';
  return true;
}

export function useToolScope() {
  return useContext(ToolScopeContext);
}
