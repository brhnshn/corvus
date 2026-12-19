import { memo } from 'react';
import { paths, type HistorySample } from './usePanelHistory';

export const Sparkline = memo(function Sparkline({ sample, series }: {
  sample: HistorySample;
  series: 'cpu' | 'ram';
}) {
  return <svg className="kz-spark" viewBox="0 -5 1000 110" preserveAspectRatio="none" aria-hidden="true">
    {paths(sample.points, series).map((path, index) =>
      <path key={index} d={path.includes('L') ? path : path + 'h1'}
        stroke={`var(--${series})`} strokeWidth="1.6" strokeLinecap="round"
        vectorEffect="non-scaling-stroke" fill="none" />)}
  </svg>;
});
