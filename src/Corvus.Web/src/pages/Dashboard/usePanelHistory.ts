import { useEffect, useState } from 'react';
import { metricsApi } from '../../api/metrics';
import type { SystemMetric } from '../../types';
import { ratio } from './panelMath';

const hour = 3600000;
function prepare(samples: SystemMetric[], end: number) {
  return samples.flatMap(m => {
    const time = Date.parse(m.recordedAt);
    const ram = ratio(m.ramUsedMb, m.ramTotalMb);
    const cpu = Math.round(m.cpuPercent);
    if (!Number.isFinite(time) || time < end - hour || time > end || ram == null ||
        !Number.isFinite(m.cpuPercent) || cpu < 0 || cpu > 100 || ram > 100) return [];
    return [{ time, ram, cpu, x: Math.round(1000 * (1 - (end - time) / hour)) }];
  }).sort((a, b) => a.time - b.time);
}

// A missing interval is a gap, never a zero or a slope connecting unrelated points.
export function paths(points: ReturnType<typeof prepare>, series: 'cpu' | 'ram') {
  const segments: string[] = [];
  let start = 0;
  for (let i = 0; i < points.length; i++) {
    if (i && points[i].time - points[i-1].time > 300000) start = i;
    if (i === start) segments.push('M' + points[i].x + ' ' + (100 - points[i][series]));
    else segments[segments.length - 1] += 'L' + points[i].x + ' ' + (100 - points[i][series]);
  }
  return segments;
}

export type HistorySample = {end:number; points:ReturnType<typeof prepare>};

// One request supplies the chart and its compact dashboard previews.
export function usePanelHistory(unavailable: boolean) {
  const [sample, setSample] = useState<HistorySample>();
  // Do not briefly show old history when connectivity returns.
  if (unavailable && sample) setSample(undefined);
  useEffect(() => {
    if (unavailable) return;
    let active = true;
    let pending = false;
    async function refresh() {
      if (document.hidden || pending) return;
      pending = true;
      const data = await metricsApi.getSystemMetrics('1h').catch(() => []);
      const end = Date.now();
      if (active) {
        setSample({end, points: prepare(Array.isArray(data) ? data : [], end)});
      }
      pending = false;
    }
    refresh();
    const timer = setInterval(refresh, 60000);
    document.addEventListener('visibilitychange', refresh);
    return () => {
      active = false;
      clearInterval(timer);
      document.removeEventListener('visibilitychange', refresh);
    };
  }, [unavailable]);
  return unavailable ? undefined : sample;
}
