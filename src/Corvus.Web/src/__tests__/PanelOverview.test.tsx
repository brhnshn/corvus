import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { PanelOverview, type PanelProps } from '../pages/Dashboard/PanelOverview';
import { I18nProvider } from '../i18n';

vi.mock('../api/metrics', () => ({ metricsApi: { getSystemMetrics: vi.fn(() => Promise.resolve([])) } }));

afterEach(cleanup);
const summary = { totalServices: 0, healthyServices: 0, downServices: 0, degradedServices: 0, totalContainers: 0, runningContainers: 0 };
const metrics = { id: 1, recordedAt: '', cpuPercent: 0, ramUsedMb: 100, ramTotalMb: 500, diskUsedGb: 25,
  diskTotalGb: 100, networkRxBytes: 0, networkTxBytes: 0 };
function show(state: Partial<PanelProps>) {
  const go = vi.fn();
  render(<I18nProvider initialLanguage="tr"><PanelOverview host="Demo" summary={summary} metrics={metrics}
    onNavigate={go} containers={[]} stats={{}} services={[]} warning="Kopuk" noSignal={false}
    issueCount={0} {...state}/></I18nProvider>);
  return go;
}

it('distinguishes zero usage from missing reports and avoids a 0/0 health claim', () => {
  show({});
  expect(screen.getByText('%0')).toBeTruthy();
  expect(screen.queryByText(/0 servisten/)).toBeNull();
  expect(screen.getByText('Bildirilen sorun yok')).toBeTruthy();
});

it('does not display stale telemetry when the node disconnects', () => {
  show({ noSignal: true });
  expect(screen.getByRole('meter').getAttribute('aria-valuetext')).toBe('—');
  expect(screen.queryByText('%20')).toBeNull();
  expect(screen.getByText('Kopuk')).toBeTruthy();
  expect(screen.queryByText('Bildirilen sorun yok')).toBeNull();
});

it('connects a high usage warning to the metrics page', () => {
  const go = show({ metrics: { ...metrics, diskUsedGb: 93 } });
  fireEvent.click(screen.getByText('Disk kullanımı yüksek'));
  expect(go).toHaveBeenCalledWith('metrics');
});

it('keeps the selected resource list in sync with its destination', () => {
  const go = show({ metrics: null });
  fireEvent.click(screen.getByRole('button', { name: /^Servisler/, pressed: false }));
  fireEvent.click(screen.getByText('Tümü'));
  expect(go).toHaveBeenCalledWith('services');
  expect(screen.getByText('Veri eksik')).toBeTruthy();
});

it('sorts the whole inventory before limiting rows and keeps missing values last', () => {
  const containers = Array.from({ length: 14 }, (_, i) => ({
    Id: String(i), Names: ['/web-' + i], Image: 'demo:' + i, State: 'running', Status: 'Up', Created: 0,
  }));
  const stats = Object.fromEntries(containers.slice(1).map(c => [c.Id, {
    containerId: c.Id, cpuPercent: Number(c.Id), memoryUsageBytes: 1024 ** 2, memoryLimitBytes: 0,
    memoryPercent: 0, networkRxBytes: 0, networkTxBytes: 0,
  }]));
  show({ containers, stats });
  const order = screen.getByRole('button', { name: /Sırala.*CPU/ });
  fireEvent.click(order);
  expect(screen.getAllByRole('button', { expanded: false })).toHaveLength(12);
  const row = screen.getAllByRole('button', { expanded: false })[0];
  expect(row.textContent).toContain('web-13');
  fireEvent.click(row);
  expect(screen.getByText('demo:13')).toBeTruthy();
  fireEvent.click(order);
  expect(screen.getAllByRole('button', { expanded: false })[0].textContent).toContain('web-1');
  expect(screen.queryByText('web-0')).toBeNull();
  expect(containers[0].Id).toBe('0');
});
