import { fetchJson } from './http';
import { systemsApi } from './systems';

export interface Operation {
  id: string;
  method: string;
  route: string;
  description: string;
  targeted: boolean;
  requiresAllSystems: boolean;
  remoteOnly: boolean;
  localOnly: boolean;
  mandatoryApproval: boolean;
  highRisk: boolean;
  resourceScoped: boolean;
  readOnly: boolean;
}

export interface Permission {
  operation: string;
  systemId: string;
  resourceId: string;
  approval: boolean;
}

export interface Grant {
  name: string;
  expiresAt: string;
  fullAccess: boolean;
  includeFutureOperations: boolean;
  includeFutureSystems: boolean;
  hub: boolean;
  systemIds: string[];
  permissions: Permission[];
}

export interface Connection extends Grant {
  id: string;
  owner: string;
  revoked: boolean;
  revision: number;
}

interface Approval extends Omit<Permission, 'approval'> {
  id: string;
  connectionId: string;
  expiresAt: string;
  preview: string;
  digest: string;
}

interface Audit {
  timestamp: string;
  connectionId: string;
  owner: string;
  operation: string;
  systemId: string;
  result: string;
}

const path = '/mcp/connections';
const connectionPath = (id: string) => path + '/' + encodeURIComponent(id);

export const mcp = {
  connections: (signal: AbortSignal) => fetchJson<Connection[]>(path, { signal, cache: 'no-store' }),
  async load() {
    const [connections, approvals, audit, catalog, systems] = await Promise.all([
      fetchJson<Connection[]>(path),
      fetchJson<Approval[]>('/mcp/approvals'),
      fetchJson<Audit[]>('/mcp/audit'),
      fetchJson<Operation[]>('/mcp/catalog'),
      systemsApi.getSystems(),
    ]);
    return { connections, approvals, audit, catalog, systems, loadedAt: Date.now() };
  },
  create: (grant: Grant) =>
    fetchJson<{ connection: Connection; token: string }>(path, { method: 'POST', body: JSON.stringify(grant) }),
  update: (connection: Connection, grant: Grant) =>
    fetchJson<{ connection: Connection; token: string }>(connectionPath(connection.id), {
      method: 'PUT', body: JSON.stringify({ ...grant, revision: connection.revision }),
    }),
  revoke: (id: string) => fetchJson(connectionPath(id), { method: 'DELETE' }),
  decide: (id: string, decision: 'approve' | 'deny') =>
    fetchJson('/mcp/approvals/' + encodeURIComponent(id) + '/' + decision, { method: 'POST' }),
};

export type McpData = Awaited<ReturnType<typeof mcp.load>>;
