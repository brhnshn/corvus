import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { I18nProvider } from '../i18n';
import { ResourceCards } from '../pages/Dashboard/ResourceCards';
import { readLayout } from '../components/layout/layoutMode';

afterEach(() => {
  cleanup();
  localStorage.clear();
});

it('uses the history dashboard by default and honors the saved overview choice', () => {
  localStorage.setItem('corvus_theme_mode', 'light');
  expect(readLayout()).toBe(true);
  localStorage.setItem('corvus_layout', 'classic');
  expect(readLayout()).toBe(false);
});

it('keeps missing measurements distinct from zero and routes each card to its detail page', () => {
  const navigate = vi.fn();
  render(<I18nProvider initialLanguage="tr">
    <ResourceCards cpu={0} ram={null} disk={91} running={1} total={2} onNavigate={navigate}/>
  </I18nProvider>);
  const cards = screen.getAllByRole('button');
  expect(cards[0]).toHaveTextContent('%0');
  expect(cards[1]).toHaveTextContent('—');
  expect(cards[2]).toHaveAttribute('data-high', 'true');
  expect(cards[3]).toHaveTextContent('1 / 2');
  cards.forEach(card => fireEvent.click(card));
  expect(navigate.mock.calls.flat()).toEqual(['metrics', 'metrics', 'metrics', 'containers']);
});

it('does not join gaps in compact telemetry or invent a history for disk and container counts', () => {
  const points = [0, 1, 15, 16].map(i => ({time: i * 60000, x: i * 10, cpu: 10, ram: 20}));
  const { container } = render(<I18nProvider>
    <ResourceCards cpu={10} ram={20} disk={null} sample={{ end: 960000, points }}/>
  </I18nProvider>);
  const charts = container.querySelectorAll('svg.kz-spark');
  expect(charts).toHaveLength(2);
  charts.forEach(chart => expect(chart.querySelectorAll('path')).toHaveLength(2));
});
