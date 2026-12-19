import type { SystemStatus } from '../types/systems';

export function resolveHubUrl(customOverride?: string): string {
  if (customOverride && customOverride.trim().length > 0) {
    return customOverride.trim().replace(/\/+$/, '');
  }
  if (typeof window !== 'undefined' && window.location && window.location.origin) {
    return window.location.origin;
  }
  return 'http://localhost:8090';
}

export function generateDockerRunCommand(options: {
  hubUrl: string;
  nodeKey: string;
  containerName?: string;
  imageTag?: string;
}): string {
  const hub = options.hubUrl.replace(/\/+$/, '');
  const name = options.containerName || 'corvus-agent';
  const tag = options.imageTag || 'ghcr.io/brhnshn/corvus-agent:latest';

  return `docker run -d --name ${name} --restart unless-stopped \\
  -v /var/run/docker.sock:/var/run/docker.sock \\
  -e HUB_URL="${hub}" \\
  -e NODE_KEY="${options.nodeKey}" \\
  ${tag}`;
}

export function formatBytes(bytes?: number, decimals: number = 1): string {
  if (!bytes || bytes === 0) return '0 B';
  const k = 1024;
  const dm = decimals < 0 ? 0 : decimals;
  const sizes = ['B', 'KB', 'MB', 'GB', 'TB', 'PB'];
  const i = Math.floor(Math.log(bytes) / Math.log(k));
  return `${parseFloat((bytes / Math.pow(k, i)).toFixed(dm))} ${sizes[i]}`;
}

export function formatBitrate(bytesPerSec?: number): string {
  if (!bytesPerSec || bytesPerSec === 0) return '0 B/s';
  if (bytesPerSec < 1024) return `${bytesPerSec.toFixed(0)} B/s`;
  if (bytesPerSec < 1024 * 1024) return `${(bytesPerSec / 1024).toFixed(1)} KB/s`;
  return `${(bytesPerSec / (1024 * 1024)).toFixed(1)} MB/s`;
}

export function getSystemStatusTheme(status: SystemStatus): {
  dotColor: string;
  textColor: string;
  badgeBg: string;
  badgeBorder: string;
} {
  switch (status) {
    case 'online':
      return {
        dotColor: 'bg-status-up',
        textColor: 'text-status-up',
        badgeBg: 'bg-status-up/10',
        badgeBorder: 'border-status-up/20'
      };
    case 'degraded':
      return {
        dotColor: 'bg-status-warn',
        textColor: 'text-status-warn',
        badgeBg: 'bg-status-warn/10',
        badgeBorder: 'border-status-warn/20'
      };
    case 'offline':
      return {
        dotColor: 'bg-status-down',
        textColor: 'text-status-down',
        badgeBg: 'bg-status-down/10',
        badgeBorder: 'border-status-down/20'
      };
    case 'pending':
      return {
        dotColor: 'bg-status-warn',
        textColor: 'text-status-warn',
        badgeBg: 'bg-status-warn/10',
        badgeBorder: 'border-status-warn/20'
      };
    case 'paused':
      return {
        dotColor: 'bg-text-secondary',
        textColor: 'text-text-secondary',
        badgeBg: 'bg-white/10',
        badgeBorder: 'border-white/15'
      };
    default:
      return {
        dotColor: 'bg-cloud-200',
        textColor: 'text-cloud-200',
        badgeBg: 'bg-white/10',
        badgeBorder: 'border-white/15'
      };
  }
}
