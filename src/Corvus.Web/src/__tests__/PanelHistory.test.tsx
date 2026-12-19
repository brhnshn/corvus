import { usePanelHistory } from '../pages/Dashboard/usePanelHistory';
import { afterEach, expect, it, vi } from 'vitest';
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react';
import { metricsApi } from '../api/metrics';
import { I18nProvider } from '../i18n';
import { PanelHistory } from '../pages/Dashboard/PanelHistory';

vi.mock('../api/metrics', () => ({ metricsApi: { getSystemMetrics: vi.fn() } }));

const history = vi.mocked(metricsApi.getSystemMetrics);
function point(minutes: number, cpuPercent = 25) {
  return {
    id: minutes, cpuPercent, recordedAt: new Date(Date.now() - minutes * 60000).toISOString(),
    ramTotalMb: 512, ramUsedMb: 256, diskTotalGb: 48, diskUsedGb: 12,
    networkRxBytes: 0, networkTxBytes: 0,
  };
}
function History({ unavailable }: { unavailable: boolean }) {
  return <PanelHistory unavailable={unavailable} sample={usePanelHistory(unavailable)} />;
}
function chart(unavailable = false) {
  return <I18nProvider initialLanguage="tr"><History unavailable={unavailable}/></I18nProvider>;
}

afterEach(() => {
  cleanup();
  vi.useRealTimers();
  vi.restoreAllMocks();
  history.mockReset();
});

it('orders history by time and omits invalid, old and future values', async () => {
  history.mockResolvedValue([point(1, 72), point(62), point(-1), point(3, 101),
    point(2, 0), { ...point(4), ramTotalMb: 0 }, { ...point(2), recordedAt: '' }]);
  render(chart());
  const slider = await screen.findByRole('slider');
  expect(history).toHaveBeenCalledWith('1h');
  expect(slider.getAttribute('aria-valuemax')).toBe('1');
  expect(slider.getAttribute('aria-valuetext')).toContain('72');
  fireEvent.keyDown(slider, { key: 'Home' });
  expect(slider.getAttribute('aria-valuenow')).toBe('0');
  fireEvent.keyDown(slider, { key: 'ArrowLeft' });
  expect(slider.getAttribute('aria-valuenow')).toBe('0');
  fireEvent.keyDown(slider, { key: 'End' });
  expect(slider.getAttribute('aria-valuenow')).toBe('1');
});

it('does not draw lines across missing telemetry intervals', async () => {
  history.mockResolvedValue([point(3), point(2), point(28), point(27)]);
  const { container } = render(chart());
  await screen.findByRole('slider');
  const lines = container.querySelectorAll('path[fill="none"]');
  expect(lines).toHaveLength(4);
  lines.forEach(path => expect(path.getAttribute('d')?.match(/L/g)).toHaveLength(1));
});

it('does not query disconnected hosts and hides a failed request without inventing samples', async () => {
  history.mockRejectedValue(new Error('unavailable'));
  const view = render(chart(true));
  expect(history).not.toHaveBeenCalled();
  await act(async () => view.rerender(chart()));
  expect(history).toHaveBeenCalledTimes(1);
  expect(view.container.querySelector('svg')).toBeNull();
  expect(screen.queryByRole('slider')).toBeNull();
});

it('pauses background polling, avoids overlapping requests and drops late responses', async () => {
  vi.useFakeTimers();
  const hidden = vi.spyOn(document, 'hidden', 'get').mockReturnValue(true);
  let complete!: (values: ReturnType<typeof point>[]) => void;
  history.mockReturnValue(new Promise(resolve => { complete = resolve; }));
  const view = render(chart());
  await act(async () => vi.advanceTimersByTimeAsync(120000));
  expect(history).not.toHaveBeenCalled();
  hidden.mockReturnValue(false);
  fireEvent(document, new Event('visibilitychange'));
  await act(async () => vi.advanceTimersByTimeAsync(120000));
  expect(history).toHaveBeenCalledTimes(1);
  view.rerender(chart(true));
  await act(async () => complete([point(1), point(2)]));
  expect(screen.queryByRole('slider')).toBeNull();
  expect(vi.getTimerCount()).toBe(0);
});
