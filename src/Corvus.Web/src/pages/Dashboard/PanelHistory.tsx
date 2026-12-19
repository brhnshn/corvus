import { memo, useId, useMemo, useState } from 'react';
import { useI18n } from '../../i18n';
import { paths, type HistorySample } from './usePanelHistory';

const hour = 3600000;
export const PanelHistory = memo(function PanelHistory({ unavailable, sample }: {unavailable: boolean; sample?: HistorySample}) {
  const { t, language } = useI18n();
  const id = useId();
  const [cursor, setCursor] = useState<{ index: number; end: number }>();
  const selected = cursor && cursor.end === sample?.end ? cursor.index : undefined;
  function select(index?: number) {
    setCursor(index == null || !sample ? undefined : { index, end: sample.end });
  }
  const fmt = useMemo(() => new Intl.DateTimeFormat(language, { hour:'2-digit', minute:'2-digit', hourCycle:'h23' }), [language]);
  if (unavailable || !sample || sample.points.length < 2) return (
    <p className="history-empty">{unavailable ? t('panel.incomplete') : sample ? t('panel.noHistory') : t('common.loading')}</p>
  );
  const { points, end } = sample;
  const index = Math.min(selected ?? points.length - 1, points.length - 1);
  const point = points[index];
  const pct = (v: number) => language === 'tr' ? '%' + v : v + '%';
  const label = fmt.format(point.time) + ' · CPU ' + pct(point.cpu) + ' · RAM ' + pct(point.ram);
  function pointAt(e: React.PointerEvent<HTMLDivElement>) {
    const rect = e.currentTarget.getBoundingClientRect();
    const x = (e.clientX - rect.left) / rect.width * 1000;
    select(points.reduce((best, p, i) => Math.abs(p.x-x)<Math.abs(points[best].x-x) ? i : best,0));
  }
  return <div className="history" onPointerLeave={e => { if (e.pointerType === 'mouse') select(undefined); }}>
    <div className="history-plot">
      {[100,75,50,25,0].map(y => <span key={y} className="history-tick" style={{bottom:y+'%'}}>{y}</span>)}
      <svg viewBox="0 0 1000 100" preserveAspectRatio="none" aria-hidden="true">
        {(['ram','cpu'] as const).map(series => <g key={series} color={'var(--'+series+')'}>
          <defs><linearGradient id={id+series} x2="0%" y2="100%" gradientUnits="userSpaceOnUse">
            <stop stopColor="currentColor" stopOpacity=".36"/>
            <stop offset="1" stopColor="currentColor" stopOpacity=".015"/>
          </linearGradient></defs>
          {paths(points, series).map((line,i) => {
            const start = line.slice(1,line.indexOf(' '));
            if (!line.includes('L')) return <path key={i} d={line + 'h0.1'} stroke="currentColor"
              strokeWidth="4" strokeLinecap="round" vectorEffect="non-scaling-stroke"/>;
            return <g key={i}>
              <path d={line+'V100H'+start+'Z'} fill={'url(#'+id+series+')'}/>
              <path d={line} fill="none" stroke="currentColor" strokeWidth="2" strokeLinejoin="round"
                vectorEffect="non-scaling-stroke" strokeDasharray={series==='ram'?'6 3':undefined}/>
            </g>;
          })}
        </g>)}
      </svg>
      {selected != null && <div className="history-hover" style={{left:point.x/10+'%'}}>
        <span style={{transform:'translateX(-'+point.x/10+'%)'}}>{label}</span>
      </div>}
      <div className="history-input" role="slider" tabIndex={0} aria-label={t('panel.time')}
        aria-valuemin={0} aria-valuemax={points.length-1} aria-valuenow={index} aria-valuetext={label}
        onFocus={e => { if(e.currentTarget.matches(':focus-visible')) setCursor(v => v?.end === end ? v : { index, end }); }} onBlur={() => select(undefined)}
        onKeyDown={e => {
          const keys: Record<string, number> = {ArrowLeft:index-1, ArrowDown:index-1, ArrowRight:index+1,
            ArrowUp:index+1, Home:0, End:points.length-1};
          if (e.key === 'Escape') select(undefined);
          if (keys[e.key] != null) {
            e.preventDefault();
            select(Math.min(points.length-1, Math.max(0,keys[e.key])));
          }
        }}
        onPointerDown={pointAt} onPointerMove={pointAt}/>
    </div>
    <div className="history-axis">{[4,3,2,1,0].map(n => <span key={n}>{fmt.format(end-n*hour/4)}</span>)}</div>
  </div>;
});
