import type { Connection, Grant } from '../api/mcp';

export function initialGrant(current?: Connection): Grant {
  return {
    name: current?.name ?? '',
    expiresAt: current?.expiresAt ?? new Date(Date.now() + 30 * 86400000).toISOString(),
    hub: current?.hub ?? false,
    fullAccess: current?.fullAccess ?? false,
    includeFutureOperations: current?.includeFutureOperations ?? false,
    includeFutureSystems: current?.includeFutureSystems ?? false,
    systemIds: current?.systemIds ?? [],
    permissions: current?.permissions ?? [],
  };
}

export function localDate(value: string) {
  if (!value) return '';
  const date = new Date(value);
  return new Date(date.getTime() - date.getTimezoneOffset() * 60000).toISOString().slice(0, 16);
}

export function clientConfigs({ protocol, hostname, origin }: Location) {
  const local = ['localhost', '127.0.0.1', '[::1]'].includes(hostname);
  const url = (protocol === 'https:' || local ? origin : 'https://corvus.example.com') + '/mcp';
  return {
    'Codex · ~/.codex/config.toml': '[mcp_servers.corvus]\nurl = "' + url + '"\nbearer_token_env_var = "CORVUS_MCP_TOKEN"',
    'Claude Code · .mcp.json': JSON.stringify({
      mcpServers: { corvus: { type: 'http', url, headers: { Authorization: 'Bearer ${CORVUS_MCP_TOKEN}' } } },
    }, null, 2),
  };
}
